// QtCar configuration-change restart patch.
//
// libQtCarUtils.so.1.0.0 is on Car's read-only rootfs, so the patch is kept
// as a verified copy under /home/car/allplay and bind-mounted over the
// original while enabled.  The first byte of
// CarConfigChangeProcessRestarter::restartProcess() is replaced with RET so
// configuration changes no longer restart QtCar.  The running QtCar keeps its
// old mapping; the patch takes effect on the next QtCar start (the settings
// page exposes an explicit restart button).
#define _GNU_SOURCE
#include "rootd_qt_patch.h"

#include <dirent.h>
#include <errno.h>
#include <fcntl.h>
#include <limits.h>
#include <openssl/evp.h>
#include <stdarg.h>
#include <stdbool.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <sys/mount.h>
#include <sys/stat.h>
#include <sys/sysmacros.h>
#include <sys/types.h>
#include <time.h>
#include <sys/wait.h>
#include <unistd.h>

#define DEFAULT_TARGET "/usr/car/UI/lib/libQtCarUtils.so.1.0.0"
#define DEFAULT_DIR "/home/car/allplay/qtcar_patch"
#define DEFAULT_PREFS "/home/car/allplay/carplay_qt_patch"
#define DEFAULT_STATE "/run/allplay-rootd.qtpatch"
#define DEFAULT_SV "/sbin/sv"
#define LIB_NAME "libQtCarUtils.so.1.0.0"
#define ORIG_NAME "libQtCarUtils.so.1.0.0.orig"
#define RESTART_VERIFY_TIMEOUT_MS 12000
#define MAX_QT_PIDS 16

// QtCar UI, the vehicle bridge and the car server are the three processes that
// use CarConfigChangeProcessRestarter.  Restart the two backends first so QtCar
// comes back against already restarted peers.
struct qt_service {
    const char *service;
    const char *comm;
};
static const struct qt_service qt_services[] = {
    {"qtcar-carserver", "QtCarServer"},
    {"qtcar-vehicle", "QtCarVehicle"},
    {"qtcar", "QtCar"},
};
#define QT_SERVICE_COUNT (sizeof(qt_services) / sizeof(qt_services[0]))

// CarConfigChangeProcessRestarter::restartProcess() at vaddr 0x47daa0,
// file offset 0x47caa0 (the .text section is mapped 0x1000 higher).
#define PATCH_OFFSET 0x47CAA0ULL
#define PATCH_SIZE 5438072ULL
#define EXPECTED_ORIG_SHA "c3a70caddb881162793ce910697a2d4bc804722ae80955ed567695edd1c51ea6"
#define EXPECTED_PATCH_SHA "7d9098d1aa4e708ecb282bc0e4465be14d7af2430f4944d4cfcfd307f50e0315"
static const unsigned char expected_prologue[10] = {
    0x41, 0x57, 0x41, 0x56, 0x41, 0x55, 0x41, 0x54, 0x55, 0x53
};

enum { PATCH_PATH_MAX = 4096, PATCH_DERIVED_MAX = 8192 };
static char target_path[PATCH_PATH_MAX];
static char patch_dir[PATCH_PATH_MAX];
static char orig_path[PATCH_DERIVED_MAX];
static char patched_path[PATCH_DERIVED_MAX];
static char prefs_path[PATCH_PATH_MAX];
static char state_path[PATCH_PATH_MAX];
static char sv_path[PATCH_PATH_MAX];
static char expected_sha[65];
static unsigned long long patch_offset = PATCH_OFFSET;
static unsigned long long patch_size = PATCH_SIZE;
static int current_state = -1;

#ifdef ROOTD_QT_PATCH_TEST
extern int rootd_qt_patch_test_mount_state(const char *target, const char *patched);
static const char *test_env(const char *name, const char *fallback) {
    const char *value = getenv(name);
    return value && *value ? value : fallback;
}
#endif

static void log_patch(const char *fmt, ...) {
    va_list ap;
    fputs("allplay-rootd: qtcar-patch: ", stderr);
    va_start(ap, fmt);
    vfprintf(stderr, fmt, ap);
    va_end(ap);
    fputc('\n', stderr);
    fflush(stderr);
}

static void build_paths(void) {
#ifdef ROOTD_QT_PATCH_TEST
    snprintf(target_path, sizeof target_path, "%s", test_env("ALLPLAY_QT_PATCH_TARGET", DEFAULT_TARGET));
    snprintf(patch_dir, sizeof patch_dir, "%s", test_env("ALLPLAY_QT_PATCH_DIR", DEFAULT_DIR));
    snprintf(prefs_path, sizeof prefs_path, "%s", test_env("ALLPLAY_QT_PATCH_PREFS", DEFAULT_PREFS));
    snprintf(state_path, sizeof state_path, "%s", test_env("ALLPLAY_ROOTD_QT_PATCH", DEFAULT_STATE));
    snprintf(sv_path, sizeof sv_path, "%s", test_env("ALLPLAY_QT_PATCH_SV", DEFAULT_SV));
    snprintf(expected_sha, sizeof expected_sha, "%s", test_env("ALLPLAY_QT_PATCH_SHA256", EXPECTED_ORIG_SHA));
    const char *off = getenv("ALLPLAY_QT_PATCH_OFFSET");
    const char *size = getenv("ALLPLAY_QT_PATCH_SIZE");
    patch_offset = off && *off ? strtoull(off, NULL, 0) : PATCH_OFFSET;
    patch_size = size && *size ? strtoull(size, NULL, 0) : PATCH_SIZE;
#else
    snprintf(target_path, sizeof target_path, "%s", DEFAULT_TARGET);
    snprintf(patch_dir, sizeof patch_dir, "%s", DEFAULT_DIR);
    snprintf(prefs_path, sizeof prefs_path, "%s", DEFAULT_PREFS);
    snprintf(state_path, sizeof state_path, "%s", DEFAULT_STATE);
    snprintf(sv_path, sizeof sv_path, "%s", DEFAULT_SV);
    snprintf(expected_sha, sizeof expected_sha, "%s", EXPECTED_ORIG_SHA);
#endif
    snprintf(orig_path, sizeof orig_path, "%s/%s", patch_dir, ORIG_NAME);
    snprintf(patched_path, sizeof patched_path, "%s/%s", patch_dir, LIB_NAME);
}

static bool write_all(int fd, const char *data, size_t len) {
    while (len) {
        ssize_t n = write(fd, data, len);
        if (n < 0 && errno == EINTR) continue;
        if (n <= 0) return false;
        data += n;
        len -= (size_t)n;
    }
    return true;
}

static bool sha256_file(const char *path, char out[65]) {
    int fd = open(path, O_RDONLY | O_CLOEXEC | O_NOFOLLOW);
    if (fd < 0) return false;
    EVP_MD_CTX *ctx = EVP_MD_CTX_new();
    bool ok = ctx && EVP_DigestInit_ex(ctx, EVP_sha256(), NULL) == 1;
    unsigned char buf[65536];
    while (ok) {
        ssize_t n = read(fd, buf, sizeof buf);
        if (n < 0 && errno == EINTR) continue;
        if (n < 0) ok = false;
        else if (n == 0) break;
        else if (EVP_DigestUpdate(ctx, buf, (size_t)n) != 1) ok = false;
    }
    unsigned char digest[EVP_MAX_MD_SIZE];
    unsigned int digest_len = 0;
    if (ok && EVP_DigestFinal_ex(ctx, digest, &digest_len) == 1 && digest_len == 32) {
        static const char hex[] = "0123456789abcdef";
        for (unsigned i = 0; i < digest_len; ++i) {
            out[i * 2] = hex[digest[i] >> 4];
            out[i * 2 + 1] = hex[digest[i] & 15];
        }
        out[64] = 0;
    } else {
        ok = false;
    }
    EVP_MD_CTX_free(ctx);
    close(fd);
    return ok;
}

static bool read_at(int fd, unsigned long long offset, void *buf, size_t len) {
    ssize_t n = pread(fd, buf, len, (off_t)offset);
    return n == (ssize_t)len;
}

static bool write_at(int fd, unsigned long long offset, const void *buf, size_t len) {
    const char *p = buf;
    size_t done = 0;
    while (done < len) {
        ssize_t n = pwrite(fd, p + done, len - done, (off_t)(offset + done));
        if (n < 0 && errno == EINTR) continue;
        if (n <= 0) return false;
        done += (size_t)n;
    }
    return true;
}

static bool ensure_patch_dir(void) {
    struct stat st;
    if (lstat(patch_dir, &st) < 0) {
        if (errno != ENOENT || mkdir(patch_dir, 0755) < 0) {
            log_patch("cannot create %s: %s", patch_dir, strerror(errno));
            return false;
        }
        if (lstat(patch_dir, &st) < 0) return false;
    }
    if (!S_ISDIR(st.st_mode) || st.st_uid != geteuid() || (st.st_mode & 0022)) {
        log_patch("unsafe patch directory %s", patch_dir);
        return false;
    }
    return true;
}

// Copies src into a fresh temporary file beside dest and renames it into
// place.  The source descriptor stays open across the copy so the bytes we
// verify are not affected by the destination path being bind-mounted.
static bool copy_to_temp(const char *src, const char *dest, char *tmp, size_t cap,
                         int *src_fd_out, int *out_fd_out, unsigned long long *size_out) {
    int in = open(src, O_RDONLY | O_CLOEXEC | O_NOFOLLOW);
    if (in < 0) return false;
    int n = snprintf(tmp, cap, "%s.tmp.%ld", dest, (long)getpid());
    if (n <= 0 || (size_t)n >= cap) {
        close(in);
        errno = ENAMETOOLONG;
        return false;
    }
    unlink(tmp);
    int out = open(tmp, O_RDWR | O_CREAT | O_EXCL | O_CLOEXEC | O_NOFOLLOW, 0755);
    if (out < 0) {
        close(in);
        return false;
    }
    unsigned char buf[65536];
    unsigned long long total = 0;
    bool ok = true;
    while (ok) {
        ssize_t r = read(in, buf, sizeof buf);
        if (r < 0 && errno == EINTR) continue;
        if (r < 0) ok = false;
        else if (r == 0) break;
        else if (!write_all(out, (const char *)buf, (size_t)r)) ok = false;
        else total += (unsigned long long)r;
    }
    if (ok && fchmod(out, 0755) != 0) ok = false;
    if (ok && fsync(out) != 0) ok = false;
    if (!ok) {
        int saved = errno;
        close(in);
        close(out);
        unlink(tmp);
        errno = saved;
        return false;
    }
    *src_fd_out = in;
    *out_fd_out = out;
    *size_out = total;
    return true;
}

static int mount_state(void) {
#ifdef ROOTD_QT_PATCH_TEST
    return rootd_qt_patch_test_mount_state(target_path, patched_path);
#else
    // A bind mount on /home shows the backing block device in /proc/mounts,
    // not the source path.  /proc/self/mountinfo still exposes the target
    // mountpoint; verify ownership by comparing the mounted file's inode with
    // our verified patched copy.
    FILE *f = fopen("/proc/self/mountinfo", "re");
    if (!f) return -1;
    char line[4096];
    bool mounted = false;
    while (fgets(line, sizeof line, f)) {
        unsigned major = 0, minor = 0;
        char root[2048], mountpoint[2048];
        if (sscanf(line, "%*d %*d %u:%u %2047s %2047s", &major, &minor,
                   root, mountpoint) == 4 && strcmp(mountpoint, target_path) == 0) {
            mounted = true;
            break;
        }
    }
    fclose(f);
    if (!mounted) return 0;
    struct stat target_st, patch_st;
    if (stat(target_path, &target_st) != 0 || stat(patched_path, &patch_st) != 0) return -1;
    return target_st.st_dev == patch_st.st_dev && target_st.st_ino == patch_st.st_ino ? 1 : -1;
#endif
}

static bool orig_is_valid(void) {
    struct stat st;
    if (lstat(orig_path, &st) < 0 || !S_ISREG(st.st_mode) || st.st_uid != geteuid() ||
        (st.st_mode & 0022) || (unsigned long long)st.st_size != patch_size)
        return false;
    char sha[65];
    if (!sha256_file(orig_path, sha) || strcmp(sha, expected_sha) != 0) return false;
    int fd = open(orig_path, O_RDONLY | O_CLOEXEC | O_NOFOLLOW);
    if (fd < 0) return false;
    unsigned char prologue[sizeof expected_prologue];
    bool ok = read_at(fd, patch_offset, prologue, sizeof prologue) &&
              memcmp(prologue, expected_prologue, sizeof prologue) == 0;
    close(fd);
    return ok;
}

static bool ensure_original(void) {
    if (orig_is_valid()) return true;
    int state = mount_state();
    if (state != 0) {
        log_patch("cannot rebuild original while target is mounted differently");
        return false;
    }
    unlink(orig_path);
    char tmp[PATCH_DERIVED_MAX + 32];
    int in = -1, out = -1;
    unsigned long long size = 0;
    if (!copy_to_temp(target_path, orig_path, tmp, sizeof tmp, &in, &out, &size)) {
        log_patch("cannot copy %s: %s", target_path, strerror(errno));
        return false;
    }
    close(in);
    if (close(out) != 0) {
        unlink(tmp);
        log_patch("cannot close original copy: %s", strerror(errno));
        return false;
    }
    if (size != patch_size) {
        unlink(tmp);
        log_patch("unsupported libQtCarUtils size %llu (expected %llu)", size, patch_size);
        return false;
    }
    char sha[65] = "";
    if (!sha256_file(tmp, sha) || strcmp(sha, expected_sha) != 0) {
        unlink(tmp);
        log_patch("unsupported libQtCarUtils version (sha256 %s)", sha[0] ? sha : "unreadable");
        return false;
    }
    if (rename(tmp, orig_path) != 0) {
        int saved = errno;
        unlink(tmp);
        errno = saved;
        log_patch("cannot install original copy: %s", strerror(errno));
        return false;
    }
    return orig_is_valid();
}

static bool patched_is_valid(void) {
    struct stat st;
    if (lstat(patched_path, &st) < 0 || !S_ISREG(st.st_mode) || st.st_uid != geteuid() ||
        (st.st_mode & 0022) || (unsigned long long)st.st_size != patch_size)
        return false;
    int fd = open(patched_path, O_RDONLY | O_CLOEXEC | O_NOFOLLOW);
    if (fd < 0) return false;
    unsigned char byte = 0;
    bool ok = read_at(fd, patch_offset, &byte, 1) && byte == 0xC3;
    close(fd);
    if (!ok) return false;
#ifndef ROOTD_QT_PATCH_TEST
    char sha[65];
    if (!sha256_file(patched_path, sha) || strcmp(sha, EXPECTED_PATCH_SHA) != 0) return false;
#endif
    return true;
}

static bool ensure_patched(void) {
    if (!ensure_original()) return false;
    if (patched_is_valid()) return true;
    char tmp[PATCH_DERIVED_MAX + 32];
    int in = -1, out = -1;
    unsigned long long size = 0;
    if (!copy_to_temp(orig_path, patched_path, tmp, sizeof tmp, &in, &out, &size)) {
        log_patch("cannot copy patched library: %s", strerror(errno));
        return false;
    }
    close(in);
    unsigned char byte = 0xC3;
    bool ok = size == patch_size && write_at(out, patch_offset, &byte, 1) && fsync(out) == 0;
    int saved = errno;
    if (close(out) != 0) ok = false;
    if (!ok || rename(tmp, patched_path) != 0) {
        if (ok) saved = errno;
        unlink(tmp);
        errno = saved;
        log_patch("cannot write patched library: %s", strerror(errno));
        return false;
    }
#ifndef ROOTD_QT_PATCH_TEST
    char sha[65];
    if (!patched_is_valid() || !sha256_file(patched_path, sha) ||
        strcmp(sha, EXPECTED_PATCH_SHA) != 0) {
        unlink(patched_path);
        log_patch("patched library checksum mismatch");
        return false;
    }
#else
    if (!patched_is_valid()) {
        unlink(patched_path);
        log_patch("patched library check failed");
        return false;
    }
#endif
    return true;
}

static bool ensure_mounted(void) {
    int state = mount_state();
    if (state == 1) return true;
    if (state < 0) {
        log_patch("target has an unexpected mount");
        return false;
    }
    if (!ensure_patch_dir() || !ensure_patched()) return false;
    if (mount(patched_path, target_path, NULL, MS_BIND, NULL) != 0) {
        log_patch("mount %s failed: %s", target_path, strerror(errno));
        return false;
    }
    if (mount_state() != 1) {
        log_patch("mount verification failed for %s", target_path);
        (void)umount2(target_path, MNT_DETACH);
        return false;
    }
    return true;
}

static bool unmount_patched(void) {
    int state = mount_state();
    if (state == 0) return true;
    if (state < 0) {
        log_patch("target has an unexpected mount");
        return false;
    }
    if (umount2(target_path, 0) != 0) {
        if (errno != EBUSY || umount2(target_path, MNT_DETACH) != 0) {
            log_patch("umount %s failed: %s", target_path, strerror(errno));
            return false;
        }
    }
    if (mount_state() != 0) {
        log_patch("umount verification failed for %s", target_path);
        return false;
    }
    return true;
}

static void publish_state(int state) {
    char tmp[PATCH_DERIVED_MAX + 32];
    int n = snprintf(tmp, sizeof tmp, "%s.tmp.%ld", state_path, (long)getpid());
    if (n <= 0 || (size_t)n >= sizeof tmp) return;
    unlink(tmp);
    int fd = open(tmp, O_WRONLY | O_CREAT | O_EXCL | O_CLOEXEC | O_NOFOLLOW, 0644);
    if (fd < 0) return;
    char line[32];
    int len = snprintf(line, sizeof line, "v1 %d\n", state < 0 ? -1 : state ? 1 : 0);
    bool ok = len > 0 && (size_t)len < sizeof line && write_all(fd, line, (size_t)len) &&
              fchmod(fd, 0444) == 0;
    if (close(fd) != 0) ok = false;
    if (!ok || rename(tmp, state_path) != 0) unlink(tmp);
}

static bool load_pref(int *value) {
    struct stat st;
    if (lstat(prefs_path, &st) < 0) {
        if (errno == ENOENT) { *value = 1; return false; }
        log_patch("cannot inspect %s: %s", prefs_path, strerror(errno));
        *value = 1;
        return true;
    }
    bool valid = S_ISREG(st.st_mode) && st.st_uid == geteuid() && st.st_nlink == 1 &&
                 !(st.st_mode & 0022) && st.st_size <= 16;
    FILE *f = valid ? fopen(prefs_path, "re") : NULL;
    if (!f) {
        log_patch("invalid preference file %s; defaulting on", prefs_path);
        *value = 1;
        return true;
    }
    char tag[8] = "";
    int parsed = -1;
    int count = fscanf(f, "%7s %d", tag, &parsed);
    fclose(f);
    if (count != 2 || strcmp(tag, "v1") || (parsed != 0 && parsed != 1)) {
        log_patch("invalid preference file %s; defaulting on", prefs_path);
        *value = 1;
        return true;
    }
    *value = parsed;
    return true;
}

static void save_pref(int value) {
    char tmp[PATCH_DERIVED_MAX + 32];
    int n = snprintf(tmp, sizeof tmp, "%s.tmp.%ld", prefs_path, (long)getpid());
    if (n <= 0 || (size_t)n >= sizeof tmp) return;
    unlink(tmp);
    int fd = open(tmp, O_WRONLY | O_CREAT | O_EXCL | O_CLOEXEC | O_NOFOLLOW, 0644);
    if (fd < 0) {
        log_patch("cannot save preference %s: %s", prefs_path, strerror(errno));
        return;
    }
    char line[16];
    int len = snprintf(line, sizeof line, "v1 %d\n", value ? 1 : 0);
    bool ok = len > 0 && (size_t)len < sizeof line && write_all(fd, line, (size_t)len) &&
              fchmod(fd, 0644) == 0;
    if (close(fd) != 0) ok = false;
    if (!ok || rename(tmp, prefs_path) != 0) {
        int saved = errno;
        unlink(tmp);
        errno = saved;
        log_patch("cannot save preference %s: %s", prefs_path, strerror(errno));
    }
}

bool rootd_qt_patch_init(void) {
    build_paths();
    current_state = -1;
    int wanted = 1;
    if (!load_pref(&wanted)) {
        // First run after installing this feature: enabled by default.
        save_pref(1);
    }
    if (wanted) {
        if (ensure_mounted()) {
            current_state = 1;
            publish_state(1);
            save_pref(1);
            log_patch("enabled");
            return true;
        }
        current_state = -1;
        publish_state(-1);
        log_patch("unavailable");
        return false;
    }
    if (!unmount_patched()) {
        current_state = -1;
        publish_state(-1);
        log_patch("unavailable");
        return false;
    }
    current_state = 0;
    publish_state(0);
    save_pref(0);
    log_patch("disabled");
    return true;
}

bool rootd_qt_patch_set(bool on) {
    if (!target_path[0]) build_paths();
    if (on) {
        if (ensure_mounted()) {
            current_state = 1;
            publish_state(1);
            save_pref(1);
            log_patch("enabled");
            return true;
        }
    } else if (unmount_patched()) {
        current_state = 0;
        publish_state(0);
        save_pref(0);
        log_patch("disabled");
        return true;
    }
    publish_state(current_state >= 0 ? current_state : -1);
    log_patch("%s failed", on ? "enable" : "disable");
    return false;
}

static bool read_comm(pid_t pid, char *out, size_t cap) {
    char path[64];
    snprintf(path, sizeof path, "/proc/%ld/comm", (long)pid);
    int fd = open(path, O_RDONLY | O_CLOEXEC);
    if (fd < 0) return false;
    char buf[64];
    ssize_t n = read(fd, buf, sizeof buf - 1);
    close(fd);
    if (n <= 0) return false;
    while (n > 0 && (buf[n - 1] == '\n' || buf[n - 1] == '\r')) --n;
    buf[n] = 0;
    if (strlen(buf) >= cap) return false;
    strcpy(out, buf);
    return true;
}

static bool find_comm_pids(const char *comm, pid_t *pids, size_t cap, size_t *count) {
    *count = 0;
    DIR *dir = opendir("/proc");
    if (!dir) return false;
    struct dirent *ent;
    while ((ent = readdir(dir)) != NULL) {
        char *end = NULL;
        long value = strtol(ent->d_name, &end, 10);
        if (value <= 0 || !end || *end) continue;
        char name[64];
        if (!read_comm((pid_t)value, name, sizeof name) || strcmp(name, comm) != 0) continue;
        if (*count < cap) pids[(*count)++] = (pid_t)value;
    }
    closedir(dir);
    return true;
}

static bool pid_in_list(pid_t pid, const pid_t *pids, size_t count) {
    for (size_t i = 0; i < count; ++i)
        if (pids[i] == pid) return true;
    return false;
}

// Check that a process has libQtCarUtils mapped from the expected backing file
// (the bind-mounted patched copy when enabled, or the original when disabled).
static bool process_maps_file(pid_t pid, const struct stat *want) {
    char path[64];
    snprintf(path, sizeof path, "/proc/%ld/maps", (long)pid);
    FILE *f = fopen(path, "re");
    if (!f) return false;
    char line[PATH_MAX + 128];
    bool matched = false;
    while (fgets(line, sizeof line, f)) {
        unsigned int maj = 0, min = 0;
        unsigned long long ino = 0;
        int consumed = 0;
        if (sscanf(line, "%*s %*s %*s %x:%x %llu %n", &maj, &min, &ino, &consumed) != 3 ||
            consumed <= 0)
            continue;
        char *map_path = line + consumed;
        while (*map_path == ' ' || *map_path == '\t') ++map_path;
        if (!strstr(map_path, LIB_NAME)) continue;
        if (maj == (unsigned int)major(want->st_dev) &&
            min == (unsigned int)minor(want->st_dev) &&
            ino == (unsigned long long)want->st_ino) {
            matched = true;
            break;
        }
    }
    fclose(f);
    return matched;
}

static bool check_restarted_processes(const struct stat *want,
                                      pid_t old_pids[QT_SERVICE_COUNT][MAX_QT_PIDS],
                                      const size_t old_counts[QT_SERVICE_COUNT]) {
    for (size_t i = 0; i < QT_SERVICE_COUNT; ++i) {
        pid_t pids[MAX_QT_PIDS];
        size_t count = 0;
        if (!find_comm_pids(qt_services[i].comm, pids, MAX_QT_PIDS, &count) || count == 0)
            return false;
        for (size_t j = 0; j < count; ++j) {
            if (pid_in_list(pids[j], old_pids[i], old_counts[i])) return false;
            if (!process_maps_file(pids[j], want)) return false;
        }
    }
    return true;
}

static bool wait_restarted_processes(const struct stat *want,
                                     pid_t old_pids[QT_SERVICE_COUNT][MAX_QT_PIDS],
                                     const size_t old_counts[QT_SERVICE_COUNT]) {
    struct timespec start, now;
    clock_gettime(CLOCK_MONOTONIC, &start);
    for (;;) {
        if (check_restarted_processes(want, old_pids, old_counts)) return true;
        clock_gettime(CLOCK_MONOTONIC, &now);
        long elapsed_ms = (now.tv_sec - start.tv_sec) * 1000L +
                          (now.tv_nsec - start.tv_nsec) / 1000000L;
        if (elapsed_ms >= RESTART_VERIFY_TIMEOUT_MS) return false;
        usleep(200000);
    }
}

static bool run_sv_restart(const char *service) {
    pid_t pid = fork();
    if (pid < 0) {
        log_patch("cannot start %s restart %s: %s", sv_path, service, strerror(errno));
        return false;
    }
    if (pid == 0) {
        int nullfd = open("/dev/null", O_WRONLY);
        if (nullfd >= 0) {
            dup2(nullfd, STDOUT_FILENO);
            if (nullfd > STDERR_FILENO) close(nullfd);
        }
        execl(sv_path, "sv", "restart", service, (char *)NULL);
        _exit(127);
    }
    int status = 0;
    while (waitpid(pid, &status, 0) < 0 && errno == EINTR) {}
    if (!WIFEXITED(status) || WEXITSTATUS(status) != 0) {
        log_patch("cannot launch %s restart %s", sv_path, service);
        return false;
    }
    return true;
}

bool rootd_qt_patch_restart(void) {
    if (!sv_path[0]) build_paths();
    int mounted = mount_state();
    if (current_state < 0 || mounted < 0 ||
        (current_state == 1 && mounted != 1) ||
        (current_state == 0 && mounted != 0)) {
        log_patch("cannot restart QtCar processes: patch state is inconsistent");
        return false;
    }
    struct stat want;
    if (stat(target_path, &want) != 0) {
        log_patch("cannot inspect %s: %s", target_path, strerror(errno));
        return false;
    }
    pid_t old_pids[QT_SERVICE_COUNT][MAX_QT_PIDS];
    size_t old_counts[QT_SERVICE_COUNT];
    memset(old_pids, 0, sizeof old_pids);
    memset(old_counts, 0, sizeof old_counts);
    for (size_t i = 0; i < QT_SERVICE_COUNT; ++i)
        (void)find_comm_pids(qt_services[i].comm, old_pids[i], MAX_QT_PIDS, &old_counts[i]);
    for (size_t i = 0; i < QT_SERVICE_COUNT; ++i) {
        if (!run_sv_restart(qt_services[i].service)) return false;
    }
#ifdef ROOTD_QT_PATCH_TEST
    const char *skip_verify = getenv("ALLPLAY_QT_PATCH_TEST_SKIP_VERIFY");
    if (skip_verify && *skip_verify && strcmp(skip_verify, "0") != 0) {
        log_patch("restart verification skipped in test");
        return true;
    }
#endif
    if (!wait_restarted_processes(&want, old_pids, old_counts)) {
        log_patch("QtCar/QtCarVehicle/QtCarServer did not all reload %s",
                  current_state == 1 ? "the patched library" : "the original library");
        return false;
    }
    log_patch("QtCar/QtCarVehicle/QtCarServer restart verified (%s library)",
              current_state == 1 ? "patched" : "original");
    return true;
}
