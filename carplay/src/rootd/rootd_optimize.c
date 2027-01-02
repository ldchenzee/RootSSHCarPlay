// One-shot cache/log cleanup and stale diagnostic shell reaping requested
// from the settings page. Runs as a short-lived root worker under rootd.
#define _GNU_SOURCE
#include "rootd_optimize.h"

#include <ctype.h>
#include <dirent.h>
#include <errno.h>
#include <fcntl.h>
#include <signal.h>
#include <stdarg.h>
#include <stdbool.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <sys/stat.h>
#include <sys/types.h>
#include <sys/wait.h>
#include <time.h>
#include <unistd.h>

#define DEFAULT_STATE "/run/allplay-rootd.optimize"
#define WORKER_TIMEOUT_MS 8000LL
#define LOG_MAX_AGE_SECONDS (3LL * 24 * 3600)
#define TMP_MAX_AGE_SECONDS (6LL * 3600)
#define CACHE_MAX_AGE_SECONDS (14LL * 24 * 3600)
#define SHELL_MIN_AGE_SECONDS 30LL

static char state_path[256];
static pid_t worker;
static long long worker_deadline;

static long long now_ms(void) {
    struct timespec ts;
    clock_gettime(CLOCK_MONOTONIC, &ts);
    return (long long)ts.tv_sec * 1000 + ts.tv_nsec / 1000000;
}

static void log_optimize(const char *fmt, ...) {
    va_list ap;
    va_start(ap, fmt);
    fputs("allplay-rootd: ", stderr);
    vfprintf(stderr, fmt, ap);
    fputc('\n', stderr);
    fflush(stderr);
    va_end(ap);
}

static void build_paths(void) {
    const char *env = getenv("ALLPLAY_OPTIMIZE_STATE");
    snprintf(state_path, sizeof state_path, "%s", env && *env ? env : DEFAULT_STATE);
}

static void publish(const char *status, long long stamp, int procs, int mem_mb, int garbage_kb) {
    if (!state_path[0]) return;
    char tmp[sizeof state_path + 32];
    snprintf(tmp, sizeof tmp, "%s.tmp.%ld", state_path, (long)getpid());
    int fd = open(tmp, O_WRONLY | O_CREAT | O_TRUNC | O_CLOEXEC, 0644);
    if (fd < 0) return;
    char line[128];
    int len = !strcmp(status, "done")
                  ? snprintf(line, sizeof line, "done %lld %d %d %d\n", stamp, procs, mem_mb, garbage_kb)
                  : snprintf(line, sizeof line, "%s %lld\n", status, stamp);
    bool ok = len > 0 && (size_t)len < sizeof line && write(fd, line, (size_t)len) == len &&
              fchmod(fd, 0444) == 0;
    if (close(fd) != 0) ok = false;
    if (!ok || rename(tmp, state_path) != 0) unlink(tmp);
}

static bool has_suffix(const char *s, const char *suffix) {
    size_t a = strlen(s), b = strlen(suffix);
    return a >= b && !strcmp(s + a - b, suffix);
}

static bool has_prefix(const char *s, const char *prefix) {
    return !strncmp(s, prefix, strlen(prefix));
}

static bool regular_file(const char *path, struct stat *st) {
    struct stat local;
    if (!st) st = &local;
    return lstat(path, st) == 0 && S_ISREG(st->st_mode);
}

static void add_file_bytes(long long *total, const char *path, const struct stat *st) {
    if (st->st_size > 0 && unlink(path) == 0) *total += st->st_size;
}

// Remove archived s6-log files older than three days. The live "current"
// file and recent archives stay untouched so active logging is unaffected.
static void cleanup_log_dir(const char *dir_path, long long now, long long *garbage_bytes) {
    char current_path[512];
    int n = snprintf(current_path, sizeof current_path, "%s/current", dir_path);
    struct stat st;
    if (n <= 0 || (size_t)n >= sizeof current_path || !regular_file(current_path, &st)) return;
    DIR *dir = opendir(dir_path);
    if (!dir) return;
    struct dirent *ent;
    long long cutoff = now - LOG_MAX_AGE_SECONDS;
    while ((ent = readdir(dir)) != NULL) {
        if (ent->d_name[0] != '@' || !has_suffix(ent->d_name, ".s")) continue;
        char path[512];
        n = snprintf(path, sizeof path, "%s/%s", dir_path, ent->d_name);
        if (n <= 0 || (size_t)n >= sizeof path) continue;
        if (!regular_file(path, &st) || (long long)st.st_mtime > cutoff) continue;
        add_file_bytes(garbage_bytes, path, &st);
    }
    closedir(dir);
}

static void cleanup_old_logs(long long now, long long *garbage_bytes) {
    DIR *root = opendir("/var/log");
    if (!root) return;
    cleanup_log_dir("/var/log", now, garbage_bytes);
    struct dirent *ent;
    while ((ent = readdir(root)) != NULL) {
        if (ent->d_name[0] == '.') continue;
        char dir_path[384];
        int n = snprintf(dir_path, sizeof dir_path, "/var/log/%s", ent->d_name);
        if (n <= 0 || (size_t)n >= sizeof dir_path) continue;
        struct stat st;
        if (lstat(dir_path, &st) != 0 || !S_ISDIR(st.st_mode)) continue;
        cleanup_log_dir(dir_path, now, garbage_bytes);
    }
    closedir(root);
}

static bool stale_tmp_name(const char *name) {
    if (has_suffix(name, ".jpg") || has_suffix(name, ".png") || has_suffix(name, ".jpeg"))
        return true;
    if (has_prefix(name, "grab-") || has_prefix(name, "gwxfer_") || has_prefix(name, "hs_") ||
        has_prefix(name, "fc_") || has_prefix(name, "hermes_"))
        return true;
    return !strcmp(name, "xov.log") || !strcmp(name, "udsdebug_now.log") ||
           !strcmp(name, "map_socat.log") || !strcmp(name, "socat_hs.log");
}

static void cleanup_tmp_files(long long now, long long *garbage_bytes) {
    DIR *dir = opendir("/tmp");
    if (!dir) return;
    struct dirent *ent;
    long long cutoff = now - TMP_MAX_AGE_SECONDS;
    while ((ent = readdir(dir)) != NULL) {
        if (ent->d_name[0] == '.' || !stale_tmp_name(ent->d_name)) continue;
        char path[384];
        int n = snprintf(path, sizeof path, "/tmp/%s", ent->d_name);
        if (n <= 0 || (size_t)n >= sizeof path) continue;
        struct stat st;
        if (!regular_file(path, &st) || (long long)st.st_mtime > cutoff) continue;
        add_file_bytes(garbage_bytes, path, &st);
    }
    closedir(dir);
}

static void cleanup_old_cache_dir(const char *dir_path, int depth, long long cutoff,
                                  long long *garbage_bytes) {
    if (depth > 3) return;
    DIR *dir = opendir(dir_path);
    if (!dir) return;
    struct dirent *ent;
    while ((ent = readdir(dir)) != NULL) {
        if (!strcmp(ent->d_name, ".") || !strcmp(ent->d_name, "..")) continue;
        char path[512];
        int n = snprintf(path, sizeof path, "%s/%s", dir_path, ent->d_name);
        if (n <= 0 || (size_t)n >= sizeof path) continue;
        struct stat st;
        if (lstat(path, &st) != 0) continue;
        if (S_ISDIR(st.st_mode)) {
            cleanup_old_cache_dir(path, depth + 1, cutoff, garbage_bytes);
        } else if (S_ISREG(st.st_mode) && (long long)st.st_mtime <= cutoff) {
            add_file_bytes(garbage_bytes, path, &st);
        }
    }
    closedir(dir);
}

typedef struct {
    pid_t pid;
    pid_t pgrp;
    int ppid, session;
    long long age;
    unsigned long rss_pages;
} ProcInfo;

static int read_proc_info(pid_t pid, ProcInfo *out, char *cmdline, size_t cmd_cap,
                          long long uptime, long long hz) {
    char path[64], buf[4096];
    snprintf(path, sizeof path, "/proc/%ld/stat", (long)pid);
    FILE *f = fopen(path, "r");
    if (!f) return 0;
    size_t len = fread(buf, 1, sizeof buf - 1, f);
    fclose(f);
    if (!len) return 0;
    buf[len] = 0;
    char *end = strrchr(buf, ')');
    if (!end) return 0;
    int ppid = 0, pgrp = 0, session = 0;
    unsigned long long starttime = 0;
    // After comm: state(3), ppid(4), pgrp(5), session(6), ... starttime(22).
    char *p = end + 1;
    for (int field = 3; field <= 22; ++field) {
        while (*p == ' ') ++p;
        if (field == 3) {
            while (*p && *p != ' ') ++p;
        } else if (field == 4) {
            ppid = (int)strtol(p, &p, 10);
        } else if (field == 5) {
            pgrp = (int)strtol(p, &p, 10);
        } else if (field == 6) {
            session = (int)strtol(p, &p, 10);
        } else if (field == 22) {
            starttime = strtoull(p, &p, 10);
        } else {
            strtoull(p, &p, 10);
        }
        if (!*p && field < 22) return 0;
    }
    long long age = uptime - (long long)(starttime / (unsigned long long)(hz > 0 ? hz : 100));
    if (cmdline && cmd_cap) {
        cmdline[0] = 0;
        snprintf(path, sizeof path, "/proc/%ld/cmdline", (long)pid);
        FILE *cf = fopen(path, "rb");
        if (!cf) return 0;
        len = fread(cmdline, 1, cmd_cap - 1, cf);
        fclose(cf);
        cmdline[len] = 0;
        for (size_t i = 0; i < len; ++i)
            if (cmdline[i] == 0) cmdline[i] = ' ';
    }
    snprintf(path, sizeof path, "/proc/%ld/statm", (long)pid);
    f = fopen(path, "r");
    unsigned long pages = 0, rss = 0;
    if (f) {
        if (fscanf(f, "%lu %lu", &pages, &rss) != 2) rss = 0;
        fclose(f);
    }
    out->pid = pid;
    out->pgrp = pgrp;
    out->ppid = ppid;
    out->session = session;
    out->age = age;
    out->rss_pages = rss;
    return 1;
}

static bool orphan_diagnostic_shell(const char *cmd) {
    if (!cmd || !*cmd) return false;
    const char *base = cmd;
    if (!strncmp(base, "/bin/sh -c ", 11) || !strncmp(base, "/usr/bin/sh -c ", 15))
        base = strstr(base, "-c ");
    else if (strncmp(base, "sh -c ", 6))
        return false;
    if (!strstr(base, "-c ")) return false;
    // Only the long-running diagnostic one-liners left behind by previous
    // maintenance sessions; everyday shells and daemons never match.
    return strstr(cmd, "echo \"===") || strstr(cmd, "echo ===") ||
           strstr(cmd, "Handshake URL") || strstr(cmd, "allplay-debug");
}

static void cleanup_orphan_shells(int *procs_out, long long *mem_bytes) {
    FILE *uf = fopen("/proc/uptime", "r");
    double uptime = 0;
    if (!uf || fscanf(uf, "%lf", &uptime) != 1) uptime = 0;
    if (uf) fclose(uf);
    long hz = sysconf(_SC_CLK_TCK);
    long page_size = sysconf(_SC_PAGESIZE);
    if (page_size <= 0) page_size = 4096;

    pid_t targets[32];
    pid_t groups[32];
    int count = 0;
    DIR *proc = opendir("/proc");
    if (!proc) return;
    struct dirent *ent;
    while ((ent = readdir(proc)) != NULL && count < 32) {
        if (!isdigit((unsigned char)ent->d_name[0])) continue;
        pid_t pid = (pid_t)strtol(ent->d_name, NULL, 10);
        if (pid <= 1) continue;
        ProcInfo info;
        char cmdline[2048];
        if (!read_proc_info(pid, &info, cmdline, sizeof cmdline, (long long)uptime, hz)) continue;
        if (info.ppid != 1 || info.pgrp <= 1 || info.session != info.pgrp ||
            info.age < SHELL_MIN_AGE_SECONDS)
            continue;
        if (!orphan_diagnostic_shell(cmdline)) continue;
        bool duplicate = false;
        for (int i = 0; i < count; ++i)
            if (targets[i] == pid) duplicate = true;
        if (duplicate) continue;
        targets[count] = pid;
        groups[count] = info.pgrp;
        ++count;
    }
    closedir(proc);

    for (int i = 0; i < count; ++i) {
        pid_t pg = groups[i];
        int members = 0;
        unsigned long long rss = 0;
        DIR *all = opendir("/proc");
        if (all) {
            while ((ent = readdir(all)) != NULL) {
                if (!isdigit((unsigned char)ent->d_name[0])) continue;
                pid_t pid = (pid_t)strtol(ent->d_name, NULL, 10);
                ProcInfo info;
                if (!read_proc_info(pid, &info, NULL, 0, (long long)uptime, hz)) continue;
                if (info.pgrp != pg) continue;
                ++members;
                rss += info.rss_pages;
            }
            closedir(all);
        }
        if (!members) continue;
        kill(-pg, SIGTERM);
        usleep(60000);
        kill(-pg, SIGKILL);
        *procs_out += members;
        *mem_bytes += (long long)rss * page_size;
    }
}

static void worker_main(void) {
    // File mtimes are wall-clock seconds; the status stamp is monotonic
    // milliseconds so the viewer can compare it with its own request time.
    long long now = (long long)time(NULL);
    long long garbage_bytes = 0;
    long long mem_bytes = 0;
    int procs = 0;
    cleanup_orphan_shells(&procs, &mem_bytes);
    cleanup_old_logs(now, &garbage_bytes);
    cleanup_tmp_files(now, &garbage_bytes);
    cleanup_old_cache_dir("/home/car/.cache", 0, now - CACHE_MAX_AGE_SECONDS, &garbage_bytes);
    int mem_mb = (int)((mem_bytes + 1024 * 1024 - 1) / (1024 * 1024));
    int garbage_kb = (int)((garbage_bytes + 1023) / 1024);
    long long done = now_ms();
    publish("done", done, procs, mem_mb, garbage_kb);
    log_optimize("optimize complete: %d procs, %dMB memory, %dKB logs/cache", procs, mem_mb, garbage_kb);
}

int rootd_optimize_init(void) {
    build_paths();
    worker = 0;
    worker_deadline = 0;
    publish("idle", 0, 0, 0, 0);
    return 0;
}

bool rootd_optimize_start(void) {
    if (worker > 0) return false;
    pid_t pid = fork();
    if (pid < 0) {
        publish("failed", now_ms(), 0, 0, 0);
        log_optimize("optimize fork failed: %s", strerror(errno));
        return false;
    }
    if (pid == 0) {
        signal(SIGHUP, SIG_DFL);
        signal(SIGTERM, SIG_DFL);
        signal(SIGINT, SIG_DFL);
        setpgid(0, 0);
        worker_main();
        _exit(0);
    }
    setpgid(pid, pid);
    worker = pid;
    worker_deadline = now_ms() + WORKER_TIMEOUT_MS;
    return true;
}

bool rootd_optimize_tick(void) {
    if (worker <= 0) return false;
    int status = 0;
    pid_t r = waitpid(worker, &status, WNOHANG);
    if (r == 0) {
        if (now_ms() < worker_deadline) return false;
        kill(-worker, SIGKILL);
        kill(worker, SIGKILL);
        while (waitpid(worker, &status, 0) < 0 && errno == EINTR) {}
        worker = 0;
        publish("failed", now_ms(), 0, 0, 0);
        log_optimize("optimize request timed out");
        return true;
    }
    if (r < 0) {
        if (errno == EINTR) return false;
        worker = 0;
        publish("failed", now_ms(), 0, 0, 0);
        log_optimize("optimize wait failed: %s", strerror(errno));
        return true;
    }
    worker = 0;
    if (!WIFEXITED(status) || WEXITSTATUS(status) != 0) {
        publish("failed", now_ms(), 0, 0, 0);
        log_optimize("optimize worker failed");
    }
    return true;
}

void rootd_optimize_close(void) {
    if (worker > 0) {
        kill(-worker, SIGKILL);
        kill(worker, SIGKILL);
        int status = 0;
        while (waitpid(worker, &status, 0) < 0 && errno == EINTR) {}
        worker = 0;
    }
    if (state_path[0]) unlink(state_path);
}