#define _GNU_SOURCE
#include "rootd_prefs.h"

#include <errno.h>
#include <fcntl.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <sys/stat.h>
#include <unistd.h>

static bool valid_value(int value) {
    return value >= -1 && value <= 1;
}

static int format(char *line, size_t size, const RootdPrefs *p) {
    return snprintf(line, size, "v1 %d %d %d %d\n", p->bluetooth, p->hotspot,
                    p->va_block, p->sim_share);
}

bool rootd_prefs_load(const char *path, RootdPrefs *out) {
    if (!path || !*path || !out) return false;
    int fd = open(path, O_RDONLY | O_CLOEXEC | O_NOFOLLOW | O_NONBLOCK);
    if (fd < 0) return false;
    struct stat st;
    char line[64] = {0}, canonical[64];
    bool ok = !fstat(fd, &st) && S_ISREG(st.st_mode) && st.st_nlink == 1 &&
              st.st_uid == geteuid() && !(st.st_mode & 0022) &&
              st.st_size > 0 && st.st_size < (off_t)sizeof line;
    if (ok) ok = read(fd, line, sizeof line) == st.st_size;
    close(fd);
    if (!ok) return false;

    RootdPrefs p = {-1, -1, -1, -1};
    char extra;
    int fields = sscanf(line, "v1 %d %d %d %d %c", &p.bluetooth, &p.hotspot,
                        &p.va_block, &p.sim_share, &extra);
    if (fields != 4 || !valid_value(p.bluetooth) || !valid_value(p.hotspot) ||
        !valid_value(p.va_block) || !valid_value(p.sim_share)) return false;
    int n = format(canonical, sizeof canonical, &p);
    if (n != st.st_size || memcmp(line, canonical, n)) return false;
    *out = p;
    return true;
}

bool rootd_prefs_save(const char *path, const RootdPrefs *p) {
    if (!path || !*path || !p || !valid_value(p->bluetooth) ||
        !valid_value(p->hotspot) || !valid_value(p->va_block) ||
        !valid_value(p->sim_share)) {
        errno = EINVAL;
        return false;
    }
    char tmp[512];
    int n = snprintf(tmp, sizeof tmp, "%s.XXXXXX", path);
    if (n <= 0 || (size_t)n >= sizeof tmp) {
        errno = ENAMETOOLONG;
        return false;
    }
    int fd = mkostemp(tmp, O_CLOEXEC);
    if (fd < 0) return false;
    char line[64];
    int len = format(line, sizeof line, p);
    bool ok = len > 0 && write(fd, line, (size_t)len) == len &&
              fsync(fd) == 0 && fchmod(fd, 0644) == 0;
    if (close(fd) != 0) ok = false;
    if (!ok || rename(tmp, path) != 0) {
        int error = errno;
        unlink(tmp);
        errno = error;
        return false;
    }
    return true;
}
