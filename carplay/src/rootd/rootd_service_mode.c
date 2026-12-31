// One-shot service-mode entry requested from the settings page.
// The privileged sdv command only runs after a P-gear and parking-brake check.
#define _GNU_SOURCE
#include "rootd_service_mode.h"

#include <errno.h>
#include <fcntl.h>
#include <poll.h>
#include <signal.h>
#include <stdarg.h>
#include <stdbool.h>
#include <stdio.h>
#include <stdlib.h>
#include <strings.h>
#include <string.h>
#include <sys/stat.h>
#include <sys/types.h>
#include <sys/wait.h>
#include <time.h>
#include <unistd.h>

#define DEFAULT_SDV "/usr/local/bin/sdv"
#define DEFAULT_LV "/usr/local/bin/lv"
#define DEFAULT_STATE "/run/allplay-rootd.service"
#define WORKER_TIMEOUT_MS 12000LL
#define LV_TIMEOUT_MS 1500LL
#define SDV_TIMEOUT_MS 8000LL
#define EXIT_NOT_PARKED 3
#define EXIT_FAILED 4

static char sdv_path[256], lv_path[256], state_path[256];
static pid_t worker;
static long long worker_deadline;

static long long now_ms(void) {
    struct timespec ts;
    clock_gettime(CLOCK_MONOTONIC, &ts);
    return (long long)ts.tv_sec * 1000 + ts.tv_nsec / 1000000;
}

static void log_service(const char *fmt, ...) {
    // Keep the service-mode log prefix identical to the daemon's other messages.
    FILE *f = stderr;
    va_list ap;
    va_start(ap, fmt);
    fputs("allplay-rootd: ", f);
    vfprintf(f, fmt, ap);
    fputc('\n', f);
    fflush(f);
    va_end(ap);
}

static void build_paths(void) {
    const char *env = getenv("ALLPLAY_SERVICE_SDV");
    snprintf(sdv_path, sizeof sdv_path, "%s", env && *env ? env : DEFAULT_SDV);
    env = getenv("ALLPLAY_SERVICE_LV");
    snprintf(lv_path, sizeof lv_path, "%s", env && *env ? env : DEFAULT_LV);
    env = getenv("ALLPLAY_SERVICE_STATE");
    snprintf(state_path, sizeof state_path, "%s", env && *env ? env : DEFAULT_STATE);
}

static bool available(void) {
    return access(sdv_path, X_OK) == 0 && access(lv_path, X_OK) == 0;
}

static void publish(const char *status) {
    if (!state_path[0]) return;
    char tmp[sizeof state_path + 32];
    snprintf(tmp, sizeof tmp, "%s.tmp.%ld", state_path, (long)getpid());
    int fd = open(tmp, O_WRONLY | O_CREAT | O_TRUNC | O_CLOEXEC, 0644);
    if (fd < 0) return;
    char line[64];
    int len = snprintf(line, sizeof line, "%s %lld\n", status, now_ms());
    bool ok = len > 0 && write(fd, line, (size_t)len) == len && fchmod(fd, 0444) == 0;
    if (close(fd) != 0) ok = false;
    if (!ok || rename(tmp, state_path) != 0) unlink(tmp);
}

static void trim_value(char *s) {
    char *p = s;
    while (*p && strchr(" \t\r\n\"'", *p)) ++p;
    if (p != s) memmove(s, p, strlen(p) + 1);
    size_t n = strlen(s);
    while (n && strchr(" \t\r\n\"'", s[n - 1])) s[--n] = 0;
}

static bool lv_value(const char *key, char *out, size_t capacity) {
    if (capacity == 0) return false;
    out[0] = 0;
    int fds[2];
    if (pipe2(fds, O_CLOEXEC) < 0) return false;
    pid_t pid = fork();
    if (pid < 0) {
        close(fds[0]);
        close(fds[1]);
        return false;
    }
    if (pid == 0) {
        signal(SIGHUP, SIG_DFL);
        signal(SIGTERM, SIG_DFL);
        signal(SIGINT, SIG_DFL);
        int null = open("/dev/null", O_RDWR);
        if (null >= 0) {
            dup2(null, STDIN_FILENO);
            dup2(null, STDERR_FILENO);
            if (null > 2) close(null);
        }
        dup2(fds[1], STDOUT_FILENO);
        close(fds[0]);
        close(fds[1]);
        execl(lv_path, lv_path, key, "1", (char *)NULL);
        _exit(127);
    }
    close(fds[1]);
    size_t len = 0;
    long long deadline = now_ms() + LV_TIMEOUT_MS;
    for (;;) {
        long long remain = deadline - now_ms();
        if (remain <= 0) break;
        struct pollfd p = {fds[0], POLLIN, 0};
        int pr = poll(&p, 1, (int)remain);
        if (pr < 0) {
            if (errno == EINTR) continue;
            break;
        }
        if (pr == 0) break;
        char buf[64];
        ssize_t n = read(fds[0], buf, sizeof buf);
        if (n > 0) {
            if (len + 1 < capacity) {
                size_t room = capacity - 1 - len;
                size_t copy = (size_t)n < room ? (size_t)n : room;
                memcpy(out + len, buf, copy);
                len += copy;
                out[len] = 0;
            }
            continue;
        }
        if (n < 0 && errno == EINTR) continue;
        break;
    }
    close(fds[0]);
    int status = 0;
    for (;;) {
        pid_t r = waitpid(pid, &status, WNOHANG);
        if (r == pid) break;
        if (r < 0) {
            if (errno == EINTR) continue;
            return false;
        }
        if (now_ms() >= deadline) {
            kill(pid, SIGKILL);
            while (waitpid(pid, &status, 0) < 0 && errno == EINTR) {}
            return false;
        }
        usleep(10000);
    }
    out[len] = 0;
    return WIFEXITED(status) && WEXITSTATUS(status) == 0;
}

static int wait_child(pid_t pid, long long deadline) {
    int status = 0;
    for (;;) {
        pid_t r = waitpid(pid, &status, WNOHANG);
        if (r == pid) {
            if (WIFEXITED(status)) return WEXITSTATUS(status);
            return EXIT_FAILED;
        }
        if (r < 0) {
            if (errno == EINTR) continue;
            return EXIT_FAILED;
        }
        if (now_ms() >= deadline) {
            kill(pid, SIGKILL);
            while (waitpid(pid, &status, 0) < 0 && errno == EINTR) {}
            return EXIT_FAILED;
        }
        usleep(10000);
    }
}

static int run_sdv(void) {
    pid_t pid = fork();
    if (pid < 0) return EXIT_FAILED;
    if (pid == 0) {
        signal(SIGHUP, SIG_DFL);
        signal(SIGTERM, SIG_DFL);
        signal(SIGINT, SIG_DFL);
        int null = open("/dev/null", O_RDWR);
        if (null >= 0) {
            dup2(null, STDIN_FILENO);
            dup2(null, STDOUT_FILENO);
            dup2(null, STDERR_FILENO);
            if (null > 2) close(null);
        }
        execl(sdv_path, sdv_path, "GUI_serviceMode", "true", (char *)NULL);
        _exit(127);
    }
    return wait_child(pid, now_ms() + SDV_TIMEOUT_MS);
}

static bool is_park_value(const char *value) {
    return strcasecmp(value, "P") == 0 || strcasecmp(value, "Park") == 0;
}

static bool is_invalid_value(const char *value) {
    return !value[0] || value[0] == '<' || strcasecmp(value, "invalid") == 0 ||
           strcasecmp(value, "@invalid") == 0;
}

static void worker_main(void) {
    char value[64] = "";
    // On this head unit VAPI_shiftState is often "<invalid>" while parked, so
    // fall back to the gateway diagnostic level which reports "Park".
    if (!lv_value("VAPI_shiftState", value, sizeof value)) _exit(EXIT_FAILED);
    trim_value(value);
    if (!is_park_value(value)) {
        if (!is_invalid_value(value)) _exit(EXIT_NOT_PARKED);
        value[0] = 0;
        if (!lv_value("VAPI_gtwDiagLevel", value, sizeof value)) _exit(EXIT_FAILED);
        trim_value(value);
        if (!is_park_value(value)) _exit(EXIT_NOT_PARKED);
    }

    value[0] = 0;
    if (!lv_value("VAPI_parkBrakeApplied", value, sizeof value)) _exit(EXIT_FAILED);
    trim_value(value);
    if (strcasecmp(value, "true") && strcmp(value, "1")) _exit(EXIT_NOT_PARKED);

    _exit(run_sdv() == 0 ? 0 : EXIT_FAILED);
}

int rootd_service_mode_init(void) {
    build_paths();
    worker = 0;
    worker_deadline = 0;
    if (!available()) {
        publish("unavailable");
        log_service("service-mode unavailable: sdv/lv missing");
        return -1;
    }
    publish("idle");
    return 0;
}

bool rootd_service_mode_start(void) {
    if (worker > 0) return false;
    if (!available()) {
        publish("unavailable");
        log_service("service-mode unavailable: sdv/lv missing");
        return false;
    }
    pid_t pid = fork();
    if (pid < 0) {
        publish("failed");
        log_service("service-mode fork failed: %s", strerror(errno));
        return false;
    }
    if (pid == 0) {
        signal(SIGHUP, SIG_DFL);
        signal(SIGTERM, SIG_DFL);
        signal(SIGINT, SIG_DFL);
        setpgid(0, 0);
        worker_main();
    }
    setpgid(pid, pid);
    worker = pid;
    worker_deadline = now_ms() + WORKER_TIMEOUT_MS;
    publish("busy");
    return true;
}

bool rootd_service_mode_tick(void) {
    if (worker <= 0) return false;
    int status = 0;
    pid_t r = waitpid(worker, &status, WNOHANG);
    if (r == 0) {
        if (now_ms() < worker_deadline) return false;
        kill(-worker, SIGKILL);
        kill(worker, SIGKILL);
        while (waitpid(worker, &status, 0) < 0 && errno == EINTR) {}
        worker = 0;
        publish("failed");
        log_service("service-mode request timed out");
        return true;
    }
    if (r < 0) {
        if (errno == EINTR) return false;
        worker = 0;
        publish("failed");
        log_service("service-mode wait failed: %s", strerror(errno));
        return true;
    }
    worker = 0;
    if (WIFEXITED(status) && WEXITSTATUS(status) == 0) {
        publish("entered");
        log_service("service-mode entered");
    } else if (WIFEXITED(status) && WEXITSTATUS(status) == EXIT_NOT_PARKED) {
        publish("not-parked");
        log_service("service-mode blocked: vehicle is not parked in P");
    } else {
        publish("failed");
        log_service("service-mode command failed");
    }
    return true;
}

void rootd_service_mode_close(void) {
    if (worker > 0) {
        kill(-worker, SIGKILL);
        kill(worker, SIGKILL);
        int status = 0;
        while (waitpid(worker, &status, 0) < 0 && errno == EINTR) {}
        worker = 0;
    }
    if (state_path[0]) unlink(state_path);
}