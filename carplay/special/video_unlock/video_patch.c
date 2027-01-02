#define _GNU_SOURCE
#include <stdio.h>
#include <stdlib.h>
#include <stdint.h>
#include <string.h>
#include <errno.h>
#include <dirent.h>
#include <unistd.h>
#include <sys/ptrace.h>
#include <sys/wait.h>
#include <sys/types.h>

#define MAX_TARGETS 12
#define MAX_TARGET_LEN 12

static const struct video_target {
    unsigned long offset;
    unsigned char original[MAX_TARGET_LEN];
    unsigned char patched[MAX_TARGET_LEN];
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

static unsigned long find_base(pid_t pid) {
    char p[64];
    snprintf(p, sizeof(p), "/proc/%d/maps", pid);
    FILE *f = fopen(p, "r");
    if (!f) { perror("maps"); return 0; }
    char line[1024];
    unsigned long base = 0;
    while (fgets(line, sizeof(line), f)) {
        unsigned long s, e, off;
        char perms[8], dev[32], path[512] = "";
        int n = sscanf(line, "%lx-%lx %7s %lx %31s %*s %511[^\n]",
                       &s, &e, perms, &off, dev, path);
        if (n >= 6 && strstr(path, "libQtCarGUI.so.1.0.0") && off == 0) {
            base = s;
            break;
        }
    }
    fclose(f);
    return base;
}

static int read_bytes(pid_t tid, unsigned long addr, unsigned char *buf, size_t len) {
    size_t done = 0;
    while (done < len) {
        unsigned long cur = addr + done;
        unsigned long aligned = cur & ~7UL;
        size_t shift = (size_t)(cur - aligned);
        size_t take = 8 - shift;
        if (take > len - done) take = len - done;
        errno = 0;
        long word = ptrace(PTRACE_PEEKDATA, tid, (void *)aligned, 0);
        if (word == -1 && errno) {
            perror("PEEKDATA");
            return -1;
        }
        memcpy(buf + done, ((unsigned char *)&word) + shift, take);
        done += take;
    }
    return 0;
}

static int write_bytes(pid_t tid, unsigned long addr, const unsigned char *buf, size_t len) {
    size_t done = 0;
    while (done < len) {
        unsigned long cur = addr + done;
        unsigned long aligned = cur & ~7UL;
        size_t shift = (size_t)(cur - aligned);
        size_t take = 8 - shift;
        if (take > len - done) take = len - done;
        errno = 0;
        long word = ptrace(PTRACE_PEEKDATA, tid, (void *)aligned, 0);
        if (word == -1 && errno) {
            perror("PEEKDATA");
            return -1;
        }
        memcpy(((unsigned char *)&word) + shift, buf + done, take);
        if (ptrace(PTRACE_POKEDATA, tid, (void *)aligned, (void *)word) < 0) {
            perror("POKEDATA");
            return -1;
        }
        done += take;
    }
    return 0;
}

static void print_bytes(const unsigned char *b, size_t n) {
    for (size_t i = 0; i < n; ++i) printf("%02x%s", b[i], i + 1 == n ? "" : " ");
}

int main(int argc, char **argv) {
    if (argc != 2) {
        fprintf(stderr, "usage: %s PID\n", argv[0]);
        return 2;
    }
    pid_t pid = atoi(argv[1]);
    unsigned long base = find_base(pid);
    if (!base) {
        fprintf(stderr, "libQtCarGUI base not found\n");
        return 1;
    }
    printf("pid=%d base=0x%lx\n", pid, base);

    char td[64];
    snprintf(td, sizeof(td), "/proc/%d/task", pid);
    DIR *d = opendir(td);
    if (!d) { perror("opendir task"); return 1; }

    pid_t *tids = NULL;
    size_t nt = 0, cap = 0;
    struct dirent *de;
    while ((de = readdir(d))) {
        if (de->d_name[0] < '1' || de->d_name[0] > '9') continue;
        if (nt == cap) {
            cap = cap ? cap * 2 : 256;
            pid_t *n = realloc(tids, cap * sizeof(*tids));
            if (!n) { perror("realloc"); closedir(d); free(tids); return 1; }
            tids = n;
        }
        tids[nt++] = atoi(de->d_name);
    }
    closedir(d);

    pid_t *attached = calloc(nt ? nt : 1, sizeof(*attached));
    if (!attached) { perror("calloc"); free(tids); return 1; }
    size_t na = 0;
    for (size_t i = 0; i < nt; ++i) {
        if (ptrace(PTRACE_ATTACH, tids[i], 0, 0) < 0) {
            fprintf(stderr, "attach tid %d failed: %s\n", tids[i], strerror(errno));
            continue;
        }
        int st;
        while (waitpid(tids[i], &st, __WALL) < 0 && errno == EINTR) {}
        attached[na++] = tids[i];
    }
    if (!na) {
        fprintf(stderr, "no thread attached\n");
        free(attached); free(tids);
        return 1;
    }
    printf("attached %zu/%zu threads\n", na, nt);

    pid_t tid = attached[0];
    const size_t count = sizeof targets / sizeof targets[0];
    unsigned char current[MAX_TARGETS][MAX_TARGET_LEN];
    int need_patch[MAX_TARGETS] = {0};
    int rc = 0;

    // Pre-check every site before writing anything: each must be either the
    // untouched original (200.11) or already carrying our exact patch.
    for (size_t i = 0; i < count; ++i) {
        if (targets[i].length > MAX_TARGET_LEN) { rc = 1; break; }
        unsigned long addr = base + targets[i].offset;
        if (read_bytes(tid, addr, current[i], targets[i].length) < 0) {
            fprintf(stderr, "target%zu read failed at 0x%lx\n", i + 1, addr);
            rc = 1;
            break;
        }
        if (memcmp(current[i], targets[i].original, targets[i].length) == 0) {
            need_patch[i] = 1;
        } else if (memcmp(current[i], targets[i].patched, targets[i].length) == 0) {
            need_patch[i] = 0;
        } else {
            fprintf(stderr, "target%zu (%s) unexpected bytes at 0x%lx: ",
                    i + 1, targets[i].name, addr);
            print_bytes(current[i], targets[i].length);
            fprintf(stderr, "\n");
            rc = 1;
            break;
        }
    }

    if (!rc) {
        for (size_t i = 0; i < count; ++i) {
            unsigned long addr = base + targets[i].offset;
            size_t len = targets[i].length;
            printf("target%zu %s old=", i + 1, targets[i].name);
            print_bytes(current[i], len);
            printf("\n");
            if (need_patch[i]) {
                if (write_bytes(tid, addr, targets[i].patched, len) < 0) {
                    fprintf(stderr, "target%zu write failed at 0x%lx\n", i + 1, addr);
                    rc = 1;
                    break;
                }
            }
            unsigned char verify[MAX_TARGET_LEN];
            if (read_bytes(tid, addr, verify, len) < 0) {
                fprintf(stderr, "target%zu verify read failed\n", i + 1);
                rc = 1;
                break;
            }
            int ok = memcmp(verify, targets[i].patched, len) == 0;
            printf("target%zu %s new=", i + 1, targets[i].name);
            print_bytes(verify, len);
            printf(" %s%s\n", need_patch[i] ? "" : "(already patched) ", ok ? "OK" : "MISMATCH");
            if (!ok) rc = 1;
        }
    }

    for (size_t i = 0; i < na; ++i) ptrace(PTRACE_DETACH, attached[i], 0, 0);
    free(attached);
    free(tids);
    return rc;
}
