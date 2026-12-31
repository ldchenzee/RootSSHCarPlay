// Settings-page switch for the vehicle's built-in seat adjustment feature.
// It changes only FEATURE_enableSeatAdjustment through LocalDataValue, reads
// the live value back with lv, and publishes 0/1 to a small state file read
// by carplay-view. The last confirmed choice is saved so rootd can restore it
// once after startup if QtCar reset the feature configuration.
#define _GNU_SOURCE
#include "rootd_seat.h"
#include "seat_adjust.h"

#include <errno.h>
#include <fcntl.h>
#include <signal.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <sys/stat.h>
#include <sys/types.h>
#include <sys/wait.h>
#include <time.h>
#include <unistd.h>

enum { WORKER_NONE, WORKER_READ, WORKER_WRITE };

static char state_path[256], saved_path[256], lv_path[256], gdbus_path[256];
static int seat_state = -1;
static int desired_state = -1;
static bool auto_apply_done;
static bool verify_after_write;
static int write_target;
static bool worker_active;
static int worker_kind;
static pid_t worker;
static int worker_fd = -1;
static long long worker_deadline;
static long long next_poll;
static char read_buf[128];
static size_t read_len;
static long long last_read_error_log;

static long long now_ms(void) {
    struct timespec ts;
    clock_gettime(CLOCK_MONOTONIC, &ts);
    return (long long)ts.tv_sec * 1000 + ts.tv_nsec / 1000000;
}

static void logmsg(const char *message) {
    fprintf(stderr, "allplay-rootd: seat %s\n", message);
    fflush(stderr);
}

static void build_paths(void) {
    const char *env;
    env = getenv("ALLPLAY_SEAT_STATE_FILE");
    snprintf(state_path, sizeof state_path, "%s", env && *env ? env : ALLPLAY_SEAT_STATE_FILE);
    env = getenv("ALLPLAY_SEAT_SAVED_FILE");
    snprintf(saved_path, sizeof saved_path, "%s", env && *env ? env : ALLPLAY_SEAT_SAVED_FILE);
    env = getenv("ALLPLAY_SEAT_LV");
    snprintf(lv_path, sizeof lv_path, "%s", env && *env ? env : ALLPLAY_SEAT_LV);
    env = getenv("ALLPLAY_SEAT_GDBUS");
    snprintf(gdbus_path, sizeof gdbus_path, "%s", env && *env ? env : ALLPLAY_SEAT_GDBUS);
}

static bool seat_available(void) {
    return access(lv_path, X_OK) == 0 && access(gdbus_path, X_OK) == 0;
}

static int read_desired(void) {
    FILE *f = fopen(saved_path, "re");
    if (!f) return -1;
    char value[8] = {0};
    size_t n = fread(value, 1, sizeof value - 1, f);
    fclose(f);
    if (!n) return -1;
    value[strcspn(value, " \t\r\n")] = 0;
    if (!strcmp(value, "1")) return 1;
    if (!strcmp(value, "0")) return 0;
    return -1;
}

static bool write_saved(int value) {
    char tmp[300];
    snprintf(tmp, sizeof tmp, "%s.tmp.%ld", saved_path, (long)getpid());
    int fd = open(tmp, O_WRONLY | O_CREAT | O_TRUNC | O_CLOEXEC, 0644);
    if (fd < 0) return false;
    const char *text = value ? "1\n" : "0\n";
    bool ok = write(fd, text, 2) == 2;
    if (close(fd) != 0) ok = false;
    if (!ok || rename(tmp, saved_path) != 0) {
        unlink(tmp);
        return false;
    }
    return true;
}

static bool publish_state(int value) {
    if (value < 0) {
        unlink(state_path);
        return true;
    }
    char tmp[300];
    snprintf(tmp, sizeof tmp, "%s.tmp.%ld", state_path, (long)getpid());
    int fd = open(tmp, O_WRONLY | O_CREAT | O_TRUNC | O_CLOEXEC, 0644);
    if (fd < 0) return false;
    char text[8];
    int len = snprintf(text, sizeof text, "%d\n", value);
    bool ok = len == 2 && write(fd, text, 2) == 2;
    if (fchmod(fd, 0444) != 0) ok = false;
    if (close(fd) != 0) ok = false;
    if (!ok || rename(tmp, state_path) != 0) {
        unlink(tmp);
        return false;
    }
    return true;
}

static void cancel_worker(void) {
    if (worker_fd >= 0) {
        close(worker_fd);
        worker_fd = -1;
    }
    if (worker_active && worker > 0) {
        kill(worker, SIGKILL);
        while (waitpid(worker, NULL, 0) < 0 && errno == EINTR) {}
    }
    worker_active = false;
    worker_kind = WORKER_NONE;
    worker = 0;
    read_len = 0;
}

static bool spawn_read(void) {
    int fds[2];
    if (pipe2(fds, O_CLOEXEC | O_NONBLOCK) != 0) {
        logmsg("cannot create read pipe");
        return false;
    }
    pid_t pid = fork();
    if (pid < 0) {
        close(fds[0]);
        close(fds[1]);
        logmsg("cannot fork lv");
        return false;
    }
    if (pid == 0) {
        signal(SIGHUP, SIG_DFL);
        signal(SIGTERM, SIG_DFL);
        signal(SIGINT, SIG_DFL);
        dup2(fds[1], STDOUT_FILENO);
        close(fds[0]);
        close(fds[1]);
        int nullfd = open("/dev/null", O_WRONLY);
        if (nullfd >= 0) {
            dup2(nullfd, STDERR_FILENO);
            if (nullfd > STDERR_FILENO) close(nullfd);
        }
        execl(lv_path, lv_path, ALLPLAY_SEAT_FEATURE, (char *)NULL);
        _exit(127);
    }
    close(fds[1]);
    worker = pid;
    worker_active = true;
    worker_kind = WORKER_READ;
    worker_fd = fds[0];
    worker_deadline = now_ms() + 2500;
    read_len = 0;
    memset(read_buf, 0, sizeof read_buf);
    return true;
}

static bool spawn_write(bool on) {
    pid_t pid = fork();
    if (pid < 0) {
        logmsg("cannot fork gdbus");
        return false;
    }
    if (pid == 0) {
        signal(SIGHUP, SIG_DFL);
        signal(SIGTERM, SIG_DFL);
        signal(SIGINT, SIG_DFL);
        int nullfd = open("/dev/null", O_RDWR);
        if (nullfd >= 0) {
            dup2(nullfd, STDIN_FILENO);
            dup2(nullfd, STDOUT_FILENO);
            dup2(nullfd, STDERR_FILENO);
            if (nullfd > STDERR_FILENO) close(nullfd);
        }
        execl(gdbus_path, "gdbus", "call", "--system",
              "--dest", "com.car.CenterDisplayDbus",
              "--object-path", "/LocalDataValue",
              "--method", "com.car.LocalDataValue.DataSetValueRequest",
              ALLPLAY_SEAT_FEATURE, on ? "<true>" : "<false>", (char *)NULL);
        _exit(127);
    }
    worker = pid;
    worker_active = true;
    worker_kind = WORKER_WRITE;
    worker_fd = -1;
    worker_deadline = now_ms() + 4000;
    return true;
}

static int parse_bool_output(const char *text) {
    if (strstr(text, "\"true\"") || strstr(text, "true")) return 1;
    if (strstr(text, "\"false\"") || strstr(text, "false")) return 0;
    return -1;
}

static bool finish_read(int *value, int *result) {
    char chunk[64];
    for (;;) {
        ssize_t n = read(worker_fd, chunk, sizeof chunk);
        if (n > 0) {
            size_t room = sizeof(read_buf) - 1 - read_len;
            if (room) {
                size_t copy = (size_t)n < room ? (size_t)n : room;
                memcpy(read_buf + read_len, chunk, copy);
                read_len += copy;
            }
            continue;
        }
        if (n < 0 && errno == EINTR) continue;
        break;
    }
    int status = 0;
    pid_t done = waitpid(worker, &status, WNOHANG);
    if (done == 0 && now_ms() < worker_deadline) return false;
    if (done == 0) {
        kill(worker, SIGKILL);
        do done = waitpid(worker, &status, 0); while (done < 0 && errno == EINTR);
    }
    close(worker_fd);
    worker_fd = -1;
    worker_active = false;
    worker_kind = WORKER_NONE;
    worker = 0;
    read_buf[read_len] = 0;
    if (done < 0 || !WIFEXITED(status) || WEXITSTATUS(status) != 0) {
        *result = -1;
        return true;
    }
    *value = parse_bool_output(read_buf);
    *result = 0;
    return true;
}

int rootd_seat_init(void) {
    build_paths();
    cancel_worker();
    state_path[sizeof(state_path) - 1] = 0;
    unlink(state_path);
    seat_state = -1;
    desired_state = read_desired();
    auto_apply_done = false;
    verify_after_write = false;
    write_target = 0;
    last_read_error_log = 0;
    if (!seat_available()) {
        logmsg("lv/gdbus unavailable");
        return -1;
    }
    next_poll = now_ms() + 3000;
    spawn_read();
    return -1;
}

bool rootd_seat_start(bool on) {
    if (!seat_available()) return false;
    if (worker_active && worker_kind == WORKER_WRITE) return false;
    cancel_worker();
    write_target = on ? 1 : 0;
    verify_after_write = false;
    if (!spawn_write(on)) {
        next_poll = now_ms() + 1000;
        return false;
    }
    rootd_seat_tick(&seat_state);
    return true;
}

bool rootd_seat_tick(int *state_out) {
    bool changed = false;
    long long now = now_ms();

    if (worker_active && worker_kind == WORKER_WRITE) {
        int status = 0;
        pid_t done = waitpid(worker, &status, WNOHANG);
        if (done == 0 && now < worker_deadline) {
            if (state_out) *state_out = seat_state;
            return false;
        }
        if (done == 0) {
            kill(worker, SIGKILL);
            do done = waitpid(worker, &status, 0); while (done < 0 && errno == EINTR);
        }
        worker_active = false;
        worker_kind = WORKER_NONE;
        worker = 0;
        if (done > 0 && WIFEXITED(status) && WEXITSTATUS(status) == 0) {
            char msg[80];
            snprintf(msg, sizeof msg, "set %s requested, verifying", write_target ? "on" : "off");
            logmsg(msg);
            verify_after_write = true;
            next_poll = now + 3000;
            if (!spawn_read()) verify_after_write = false;
        } else {
            char msg[80];
            snprintf(msg, sizeof msg, "set %s failed", write_target ? "on" : "off");
            logmsg(msg);
            next_poll = now + 1000;
        }
    } else if (worker_active && worker_kind == WORKER_READ) {
        int value = -1, result = -1;
        if (finish_read(&value, &result)) {
            if (result == 0 && value >= 0) {
                if (value != seat_state) {
                    seat_state = value;
                    changed = true;
                }
                if (verify_after_write) {
                    verify_after_write = false;
                    if (seat_state == write_target) {
                        desired_state = seat_state;
                        if (!write_saved(desired_state))
                            logmsg("cannot save desired value");
                        logmsg(write_target ? "on confirmed" : "off confirmed");
                    } else {
                        char msg[96];
                        snprintf(msg, sizeof msg, "set %s not confirmed (live=%d)",
                                 write_target ? "on" : "off", seat_state);
                        logmsg(msg);
                    }
                }
                if (!auto_apply_done) {
                    auto_apply_done = true;
                    if (desired_state >= 0 && desired_state != seat_state) {
                        logmsg(desired_state ? "restoring saved on" : "restoring saved off");
                        write_target = desired_state;
                        verify_after_write = false;
                        if (!spawn_write(desired_state != 0)) {
                            logmsg("cannot start saved restore");
                            next_poll = now + 3000;
                        }
                    }
                }
            } else if (now - last_read_error_log > 5000) {
                last_read_error_log = now;
                logmsg("live value read failed");
            }
            next_poll = now + 3000;
            if (changed && seat_state >= 0) {
                if (!publish_state(seat_state))
                    logmsg("cannot publish state file");
            }
        }
    }

    if (!worker_active && seat_available() && now >= next_poll) {
        if (!spawn_read()) next_poll = now + 3000;
        else next_poll = now + 3000;
    }

    if (state_out) *state_out = seat_state;
    return changed;
}

void rootd_seat_close(void) {
    cancel_worker();
    unlink(state_path);
    seat_state = -1;
}