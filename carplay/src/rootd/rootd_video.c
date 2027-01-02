// Restore the in-drive theater/fullscreen patch without restarting QtCar. The
// watcher's apply.sh writes the twelve patch sites through ptrace while QtCar
// runs in AppArmor complain mode; switching the feature off uses the same safe
// attach pattern and writes the original bytes back.
#define _GNU_SOURCE
#include "rootd_video.h"
#include "rootd_restore.h"

#include <dirent.h>
#include <errno.h>
#include <fcntl.h>
#include <signal.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <sys/ptrace.h>
#include <sys/stat.h>
#include <sys/types.h>
#include <sys/wait.h>
#include <unistd.h>

#define QTCAR_PIDFILE "/run/service/qtcar/qtcar.pid"
#define QTCAR_LIB "libQtCarGUI.so"
#define QTCAR_LABEL "/usr/car/UI/bin/QtCar"
#define COMPLAIN_PROFILE "/tmp/allplay-video-complain.profile"
#define APPLY_LOG_PREFIX "allplay-video: "

// Virtual addresses in the 200.11 libQtCarGUI.so.1.0.0 and the original /
// patched bytes for the twelve theaters/fullscreen patch sites.
#define VIDEO_MAX_TARGETS 12
static const struct video_target {
    unsigned long offset;
    unsigned char original[12];
    unsigned char patched[12];
    size_t length;
    const char *name;
} targets[] = {
    {0x3ce5fa0UL, {0x41, 0x56, 0x53},
        {0xb0, 0x01, 0xc3}, 3, "VehicleUtils::theaterModeAllowed"},
    {0x2d19f30UL, {0x41, 0x54, 0x55},
        {0xb0, 0x01, 0xc3}, 3, "TheaterManager::theaterAllowed"},
    {0x330e130UL, {0x41, 0x56, 0x53, 0x48, 0x83, 0xec},
        {0xb8, 0x01, 0x00, 0x00, 0x00, 0xc3}, 6, "VideoManager::allowVideoPlaybackInAllGears"},
    {0x330e1b0UL, {0x41, 0x56, 0x53, 0x48, 0x83, 0xec},
        {0xb8, 0x01, 0x00, 0x00, 0x00, 0xc3}, 6, "VideoManager::allowVideoAppWindowsInAllGears"},
    {0x330e230UL, {0x41, 0x55, 0x41, 0x54, 0x55, 0x53},
        {0xb8, 0x01, 0x00, 0x00, 0x00, 0xc3}, 6, "VideoManager::isVideoAllowedFront"},
    {0x330e430UL, {0x41, 0x54, 0x55, 0x53, 0x48, 0x83},
        {0xb8, 0x01, 0x00, 0x00, 0x00, 0xc3}, 6, "VideoManager::isVideoAllowedRear"},
    {0x2d26fd7UL, {0x83, 0xe5, 0xfe},
        {0x90, 0x90, 0x90}, 3, "TheaterManager::startTheater+0x227"},
    {0x2d213e0UL, {0x41, 0x57},
        {0xc3, 0x90}, 2, "TheaterManager::videoAllowedChanged"},
    {0x2bcb670UL, {0x0f, 0xb6, 0x87, 0xde, 0x08, 0x00, 0x00, 0xc3},
        {0xb0, 0x01, 0xc3, 0x90, 0x90, 0x90, 0x90, 0x90}, 8, "AppWindow::allowInReverse"},
    {0x3ce6380UL, {0x41, 0x56, 0x53, 0x48, 0x83, 0xec, 0x28, 0x64, 0x48, 0x8b, 0x04, 0x25},
        {0xb0, 0x01, 0xc3, 0x90, 0x90, 0x90, 0x90, 0x90, 0x90, 0x90, 0x90, 0x90}, 12,
        "VehicleUtils::fullscreenAppsInGearAllowed"},
    {0x3305cf1UL, {0x40, 0x88, 0x77, 0x28},
        {0xc6, 0x47, 0x28, 0x01}, 4, "ChromiumDbusSettingsManager::updateVideoEnabled+0x31"},
    {0x33060dbUL, {0x44, 0x0a, 0x70, 0x28, 0x45, 0x21, 0xee},
        {0x44, 0x0f, 0xb6, 0x70, 0x28, 0x90, 0x90}, 7,
        "ChromiumDbusSettingsManager::updateVideoEnabled+0x41b"},
};

typedef struct {
    pid_t *items;
    size_t count, capacity;
} TidList;

static bool list_has(const TidList *list, pid_t tid) {
    for (size_t i = 0; i < list->count; ++i)
        if (list->items[i] == tid) return true;
    return false;
}

static bool list_add(TidList *list, pid_t tid) {
    if (list_has(list, tid)) return true;
    if (list->count == list->capacity) {
        size_t cap = list->capacity ? list->capacity * 2 : 64;
        pid_t *grown = realloc(list->items, cap * sizeof *grown);
        if (!grown) return false;
        list->items = grown;
        list->capacity = cap;
    }
    list->items[list->count++] = tid;
    return true;
}

static pid_t read_pidfile(const char *path) {
    FILE *f = fopen(path, "re");
    if (!f) return 0;
    long value = 0;
    int n = fscanf(f, "%ld", &value);
    fclose(f);
    return n == 1 && value > 0 && value <= 0x7fffffffL ? (pid_t)value : 0;
}

static bool pid_alive(pid_t pid) {
    return pid > 0 && (kill(pid, 0) == 0 || errno == EPERM);
}

// Find the load base of libQtCarGUI. Returns 0 if the library is not mapped.
static unsigned long library_base(pid_t pid) {
    char path[64], line[1024];
    snprintf(path, sizeof path, "/proc/%ld/maps", (long)pid);
    FILE *f = fopen(path, "re");
    if (!f) return 0;
    unsigned long base = 0;
    while (fgets(line, sizeof line, f)) {
        unsigned long start, end, offset;
        char perms[8], dev[32], name[512] = "";
        if (!strstr(line, QTCAR_LIB) && !strstr(line, "libQtCarGUI")) continue;
        int n = sscanf(line, "%lx-%lx %7s %lx %31s %*s %511[^\n]",
                       &start, &end, perms, &offset, dev, name);
        if (n >= 5 && offset == 0) {
            base = start;
            break;
        }
    }
    fclose(f);
    return base;
}

static pid_t find_qtcar(void) {
    const char *env = getenv("ALLPLAY_QTCAR_PIDFILE");
    const char *pidfile = env && *env ? env : QTCAR_PIDFILE;
    pid_t pid = read_pidfile(pidfile);
    if (pid_alive(pid) && library_base(pid)) return pid;

    DIR *dir = opendir("/proc");
    if (!dir) return 0;
    struct dirent *de;
    pid_t found = 0;
    while ((de = readdir(dir))) {
        char *end = NULL;
        long value = strtol(de->d_name, &end, 10);
        if (!de->d_name[0] || !end || *end || value <= 0 || value > 0x7fffffffL) continue;
        char comm_path[64], comm[64] = "";
        snprintf(comm_path, sizeof comm_path, "/proc/%ld/comm", value);
        FILE *f = fopen(comm_path, "re");
        if (f) {
            if (fgets(comm, sizeof comm, f)) comm[strcspn(comm, "\r\n")] = 0;
            fclose(f);
        }
        if (strcmp(comm, "QtCar") && !strstr(comm, "QtCar")) continue;
        if (library_base((pid_t)value)) {
            found = (pid_t)value;
            break;
        }
    }
    closedir(dir);
    return found;
}

static bool read_bytes(pid_t tid, unsigned long address, unsigned char *out, size_t length) {
    while (length) {
        unsigned long aligned = address & ~7UL;
        size_t skip = address - aligned;
        errno = 0;
        long word = ptrace(PTRACE_PEEKDATA, tid, (void *)aligned, 0);
        if (word == -1 && errno) return false;
        const unsigned char *bytes = (const unsigned char *)&word;
        size_t take = 8 - skip;
        if (take > length) take = length;
        memcpy(out, bytes + skip, take);
        address += take;
        out += take;
        length -= take;
    }
    return true;
}

static bool write_bytes(pid_t tid, unsigned long address, const unsigned char *in, size_t length) {
    while (length) {
        unsigned long aligned = address & ~7UL;
        size_t skip = address - aligned;
        errno = 0;
        long word = ptrace(PTRACE_PEEKDATA, tid, (void *)aligned, 0);
        if (word == -1 && errno) return false;
        unsigned char *bytes = (unsigned char *)&word;
        size_t take = 8 - skip;
        if (take > length) take = length;
        memcpy(bytes + skip, in, take);
        if (ptrace(PTRACE_POKEDATA, tid, (void *)aligned, (void *)word) < 0) return false;
        address += take;
        in += take;
        length -= take;
    }
    return true;
}

static bool attach_all(pid_t pid, TidList *list) {
    for (int pass = 0; pass < 5; ++pass) {
        char path[64];
        snprintf(path, sizeof path, "/proc/%ld/task", (long)pid);
        DIR *dir = opendir(path);
        if (!dir) return false;
        size_t before = list->count;
        struct dirent *de;
        while ((de = readdir(dir))) {
            char *end = NULL;
            long value = strtol(de->d_name, &end, 10);
            if (!de->d_name[0] || !end || *end || value <= 0 || value > 0x7fffffffL) continue;
            pid_t tid = (pid_t)value;
            if (list_has(list, tid)) continue;
            if (ptrace(PTRACE_ATTACH, tid, 0, 0) < 0) {
                if (tid == pid) {
                    closedir(dir);
                    return false;
                }
                continue; // A short-lived thread may exit before attach.
            }
            int status = 0;
            pid_t waited;
            do waited = waitpid(tid, &status, __WALL); while (waited < 0 && errno == EINTR);
            if (waited != tid || !WIFSTOPPED(status)) {
                if (tid == pid) {
                    closedir(dir);
                    return false;
                }
                continue;
            }
            if (!list_add(list, tid)) {
                ptrace(PTRACE_DETACH, tid, 0, 0);
                closedir(dir);
                return false;
            }
        }
        closedir(dir);
        if (list->count == before) break; // All existing threads are stopped.
        if (pass == 4) break;
    }
    return list_has(list, pid);
}

static void detach_all(TidList *list) {
    for (size_t i = 0; i < list->count; ++i)
        ptrace(PTRACE_DETACH, list->items[i], 0, 0);
    free(list->items);
    list->items = NULL;
    list->count = list->capacity = 0;
}

static bool read_label(pid_t pid, char *out, size_t capacity) {
    char path[64];
    snprintf(path, sizeof path, "/proc/%ld/attr/apparmor/current", (long)pid);
    FILE *f = fopen(path, "re");
    if (!f) {
        snprintf(path, sizeof path, "/proc/%ld/attr/current", (long)pid);
        f = fopen(path, "re");
    }
    if (!f) return false;
    size_t n = fread(out, 1, capacity - 1, f);
    fclose(f);
    out[n] = 0;
    out[strcspn(out, "\r\n")] = 0;
    return n > 0;
}

static bool relax_armor(pid_t pid, bool *relaxed) {
    *relaxed = false;
    char label[256];
    if (!read_label(pid, label, sizeof label)) return false;
    if (strstr(label, "(complain)") || strstr(label, "unconfined")) return true;
    if (!strstr(label, "(enforce)")) return false;

    int fd = open(COMPLAIN_PROFILE, O_WRONLY | O_CREAT | O_TRUNC | O_CLOEXEC, 0644);
    if (fd < 0) {
        fprintf(stderr, APPLY_LOG_PREFIX "cannot create %s: %s\n", COMPLAIN_PROFILE, strerror(errno));
        return false;
    }
    static const char profile[] = "profile " QTCAR_LABEL " flags=(complain) {\n}\n";
    bool written = write(fd, profile, sizeof profile - 1) == (ssize_t)(sizeof profile - 1);
    if (close(fd) != 0) written = false;
    if (!written) {
        fprintf(stderr, APPLY_LOG_PREFIX "cannot write %s\n", COMPLAIN_PROFILE);
        return false;
    }
    pid_t child = fork();
    if (child < 0) {
        fprintf(stderr, APPLY_LOG_PREFIX "fork apparmor_parser: %s\n", strerror(errno));
        return false;
    }
    if (child == 0) {
        signal(SIGHUP, SIG_DFL);
        signal(SIGTERM, SIG_DFL);
        signal(SIGINT, SIG_DFL);
        execl("/sbin/apparmor_parser", "apparmor_parser", "-r", "-T", "-K",
              COMPLAIN_PROFILE, (char *)NULL);
        _exit(127);
    }
    int status = 0;
    while (waitpid(child, &status, 0) < 0) {
        if (errno != EINTR) {
            fprintf(stderr, APPLY_LOG_PREFIX "waitpid apparmor_parser: %s\n", strerror(errno));
            return false;
        }
    }
    if (!WIFEXITED(status) || WEXITSTATUS(status) != 0) {
        fprintf(stderr, APPLY_LOG_PREFIX "AppArmor relax failed (status 0x%x)\n", status);
        return false;
    }
    for (int i = 0; i < 40; ++i) {
        if (read_label(pid, label, sizeof label) &&
            (strstr(label, "(complain)") || strstr(label, "unconfined"))) {
            *relaxed = true;
            return true;
        }
        usleep(25000);
    }
    fprintf(stderr, APPLY_LOG_PREFIX "QtCar did not enter complain mode\n");
    return false;
}

int rootd_video_restore(void) {
    pid_t pid = find_qtcar();
    if (!pid) {
        fprintf(stderr, APPLY_LOG_PREFIX "QtCar not running; nothing to restore\n");
        return 0;
    }
    unsigned long base = library_base(pid);
    if (!base) {
        fprintf(stderr, APPLY_LOG_PREFIX "libQtCarGUI not mapped in QtCar pid=%ld\n", (long)pid);
        return 1;
    }

    bool relaxed = false;
    if (!relax_armor(pid, &relaxed)) {
        fprintf(stderr, APPLY_LOG_PREFIX "cannot relax QtCar AppArmor for pid=%ld\n", (long)pid);
        return 1;
    }

    TidList threads = {0};
    bool ok = attach_all(pid, &threads);
    if (!ok) {
        fprintf(stderr, APPLY_LOG_PREFIX "failed to attach all QtCar threads\n");
        detach_all(&threads);
        if (relaxed) rootd_restore_factory_now();
        return 1;
    }

    unsigned char current[VIDEO_MAX_TARGETS][12];
    bool is_patch[VIDEO_MAX_TARGETS] = {false};
    const size_t target_count = sizeof targets / sizeof targets[0];
    size_t need_restore = 0;
    for (size_t i = 0; i < target_count; ++i) {
        unsigned long address = base + targets[i].offset;
        size_t length = targets[i].length;
        if (length > 12) {
            fprintf(stderr, APPLY_LOG_PREFIX "target%zu length %zu unsupported\n", i + 1, length);
            ok = false;
            break;
        }
        if (!read_bytes(pid, address, current[i], length)) {
            fprintf(stderr, APPLY_LOG_PREFIX "cannot read target%zu at 0x%lx: %s\n",
                    i + 1, (unsigned long)address, strerror(errno));
            ok = false;
            break;
        }
        bool original = !memcmp(current[i], targets[i].original, length);
        bool patch = !memcmp(current[i], targets[i].patched, length);
        if (!original && !patch) {
            fprintf(stderr, APPLY_LOG_PREFIX "target%zu has unexpected bytes at 0x%lx\n",
                    i + 1, (unsigned long)address);
            ok = false;
            break;
        }
        is_patch[i] = patch;
        if (patch) ++need_restore;
    }

    if (ok && need_restore) {
        for (size_t i = 0; i < target_count; ++i) {
            if (!is_patch[i]) continue;
            unsigned long address = base + targets[i].offset;
            size_t length = targets[i].length;
            if (!write_bytes(pid, address, targets[i].original, length)) {
                fprintf(stderr, APPLY_LOG_PREFIX "cannot restore target%zu: %s\n",
                        i + 1, strerror(errno));
                ok = false;
                break;
            }
            fprintf(stderr, APPLY_LOG_PREFIX "restored target%zu (%s) at 0x%lx\n",
                    i + 1, targets[i].name, (unsigned long)address);
        }
    }

    detach_all(&threads);
    if (relaxed) {
        if (!rootd_restore_factory_now())
            fprintf(stderr, APPLY_LOG_PREFIX "warning: QtCar factory AppArmor restore unverified\n");
    }
    if (!ok) return 1;
    fprintf(stderr, APPLY_LOG_PREFIX "%s\n",
            need_restore ? "video patch restored in running QtCar" : "video patch already off");
    return 0;
}
