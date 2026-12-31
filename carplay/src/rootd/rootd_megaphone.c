// Settings-page control for the standalone megaphone/boombox unlock chain:
//   flag file -> switch.sh -> megaphone_ctl.sh (on/off) and watch.sh
// The rootd main loop never blocks on AppArmor or ptrace work.
#define _GNU_SOURCE
#include "rootd_megaphone.h"

#include <errno.h>
#include <fcntl.h>
#include <signal.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <sys/stat.h>
#include <sys/types.h>
#include <sys/wait.h>
#include <unistd.h>

#define DEFAULT_DIR "/home/car/megaphone_unlock"
#define WATCH_PIDFILE "/tmp/megaphone_unlock_watch.pid"

static char base_dir[512];
static char flag_path[560], switch_path[560], watch_path[560], switch_log[560], watch_log[560];
static pid_t worker;
static int worker_target;

static void logmsg(const char *message) {
    fprintf(stderr, "allplay-rootd: megaphone %s\n", message);
    fflush(stderr);
}

static void build_paths(void) {
    const char *env = getenv("ALLPLAY_MEGAPHONE_DIR");
    snprintf(base_dir, sizeof base_dir, "%s", env && *env ? env : DEFAULT_DIR);
    snprintf(flag_path, sizeof flag_path, "%s/enabled", base_dir);
    snprintf(switch_path, sizeof switch_path, "%s/switch.sh", base_dir);
    snprintf(watch_path, sizeof watch_path, "%s/watch.sh", base_dir);
    snprintf(switch_log, sizeof switch_log, "%s/switch.log", base_dir);
    snprintf(watch_log, sizeof watch_log, "%s/watch.log", base_dir);
}

static bool available(void) {
    return access(switch_path, R_OK) == 0 && access(watch_path, R_OK) == 0;
}

static int read_flag(void) {
    FILE *f = fopen(flag_path, "re");
    if (!f) return errno == ENOENT ? 1 : 0; // Existing installs stay enabled.
    char value[16] = {0};
    size_t n = fread(value, 1, sizeof value - 1, f);
    fclose(f);
    if (!n) return 1;
    value[strcspn(value, " \t\r\n")] = 0;
    if (!strcmp(value, "1")) return 1;
    if (!strcmp(value, "0")) return 0;
    return 0;
}

static bool write_flag(bool on) {
    char tmp[620];
    snprintf(tmp, sizeof tmp, "%s/.enabled.%ld.tmp", base_dir, (long)getpid());
    int fd = open(tmp, O_WRONLY | O_CREAT | O_TRUNC | O_CLOEXEC, 0644);
    if (fd < 0) return false;
    const char *text = on ? "1\n" : "0\n";
    bool ok = write(fd, text, 2) == 2;
    if (close(fd) != 0) ok = false;
    if (!ok || rename(tmp, flag_path) != 0) {
        unlink(tmp);
        return false;
    }
    return true;
}

static bool watcher_running(void) {
    FILE *f = fopen(WATCH_PIDFILE, "re");
    if (!f) return false;
    long value = 0;
    int n = fscanf(f, "%ld", &value);
    fclose(f);
    if (n != 1 || value <= 0 || value > 0x7fffffffL) return false;
    pid_t pid = (pid_t)value;
    if (kill(pid, 0) < 0 && errno != EPERM) return false;
    char path[64], cmdline[256] = "";
    snprintf(path, sizeof path, "/proc/%ld/cmdline", (long)pid);
    FILE *c = fopen(path, "re");
    if (c) {
        size_t got = fread(cmdline, 1, sizeof cmdline - 1, c);
        fclose(c);
        for (size_t i = 0; i < got; ++i)
            if (!cmdline[i]) cmdline[i] = ' ';
        cmdline[got] = 0;
    }
    return strstr(cmdline, "watch") != NULL;
}

static void start_watcher(void) {
    if (watcher_running()) return;
    pid_t child = fork();
    if (child < 0) {
        logmsg("cannot start watcher");
        return;
    }
    if (child == 0) {
        signal(SIGHUP, SIG_DFL);
        signal(SIGTERM, SIG_DFL);
        signal(SIGINT, SIG_DFL);
        setsid();
        int fd = open(watch_log, O_WRONLY | O_CREAT | O_APPEND | O_CLOEXEC, 0644);
        if (fd >= 0) {
            dup2(fd, STDOUT_FILENO);
            dup2(fd, STDERR_FILENO);
            if (fd > STDERR_FILENO) close(fd);
        }
        execl("/bin/sh", "sh", watch_path, (char *)NULL);
        _exit(127);
    }
}

int rootd_megaphone_init(void) {
    build_paths();
    worker = 0;
    if (!available()) return -1;
    int state = read_flag();
    if (state == 1) start_watcher();
    return state;
}

bool rootd_megaphone_start(bool on) {
    if (!available() || worker > 0) return false;
    if (!write_flag(on)) {
        fprintf(stderr, "allplay-rootd: megaphone write flag %s: %s\n", flag_path, strerror(errno));
        return false;
    }
    pid_t child = fork();
    if (child < 0) {
        fprintf(stderr, "allplay-rootd: megaphone fork switch.sh: %s\n", strerror(errno));
        return false;
    }
    if (child == 0) {
        signal(SIGHUP, SIG_DFL);
        signal(SIGTERM, SIG_DFL);
        signal(SIGINT, SIG_DFL);
        setsid();
        int fd = open(switch_log, O_WRONLY | O_CREAT | O_APPEND | O_CLOEXEC, 0644);
        if (fd >= 0) {
            dup2(fd, STDOUT_FILENO);
            dup2(fd, STDERR_FILENO);
            if (fd > STDERR_FILENO) close(fd);
        }
        execl("/bin/sh", "sh", switch_path, on ? "on" : "off", (char *)NULL);
        _exit(127);
    }
    worker = child;
    worker_target = on ? 1 : 0;
    return true;
}

bool rootd_megaphone_tick(int *state) {
    if (worker <= 0) return false;
    int status = 0;
    pid_t done;
    do done = waitpid(worker, &status, WNOHANG); while (done < 0 && errno == EINTR);
    if (done == 0) return false;
    int old = state ? *state : -1;
    if (done == worker) {
        if (WIFEXITED(status) && WEXITSTATUS(status) == 0) {
            if (state) *state = worker_target;
            if (worker_target == 1) start_watcher();
        } else {
            fprintf(stderr, "allplay-rootd: megaphone switch %s failed (status 0x%x)\n",
                    worker_target ? "on" : "off", status);
        }
    }
    worker = 0;
    return old >= 0 && state && *state != old;
}

void rootd_megaphone_close(void) {
    worker = 0;
}