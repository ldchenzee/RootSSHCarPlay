// Exercise the QtCar restart patch with a fake target library and fake mounts.
#define _GNU_SOURCE
#include "rootd_qt_patch.h"

#include <errno.h>
#include <fcntl.h>
#include <openssl/evp.h>
#include <stdbool.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <sys/mount.h>
#include <sys/stat.h>
#include <unistd.h>

#define CHECK(x) do { if (!(x)) { \
    fprintf(stderr, "qt-patch test failure at line %d: %s\n", __LINE__, #x); \
    exit(1); } } while (0)

static bool fake_mounted;
static bool fake_other_mount;
static bool fail_mount;
static bool fail_umount;
static char fake_target[8192], fake_patched[8192];

int __real_mount(const char *source, const char *target, const char *fstype,
                 unsigned long flags, const void *data);
int __real_umount2(const char *target, int flags);

int __wrap_mount(const char *source, const char *target, const char *fstype,
                 unsigned long flags, const void *data) {
    (void)source; (void)fstype; (void)flags; (void)data;
    if (fail_mount || strcmp(target, fake_target) != 0) {
        errno = fail_mount ? EPERM : ENOENT;
        return -1;
    }
    if (fake_other_mount) { errno = EBUSY; return -1; }
    fake_mounted = true;
    return 0;
}

int __wrap_umount2(const char *target, int flags) {
    (void)flags;
    if (fail_umount || strcmp(target, fake_target) != 0) {
        errno = EINVAL;
        return -1;
    }
    fake_mounted = false;
    return 0;
}

int rootd_qt_patch_test_mount_state(const char *target, const char *patched) {
    if (strcmp(target, fake_target) != 0) return 0;
    if (fake_mounted && strcmp(patched, fake_patched) == 0) return 1;
    return fake_other_mount || fake_mounted ? -1 : 0;
}

static void sha256_hex(const unsigned char *data, size_t len, char out[65]) {
    EVP_MD_CTX *ctx = EVP_MD_CTX_new();
    unsigned char digest[32];
    unsigned int digest_len = 0;
    CHECK(ctx && EVP_DigestInit_ex(ctx, EVP_sha256(), NULL) == 1 &&
          EVP_DigestUpdate(ctx, data, len) == 1 &&
          EVP_DigestFinal_ex(ctx, digest, &digest_len) == 1 && digest_len == 32);
    static const char hex[] = "0123456789abcdef";
    for (unsigned i = 0; i < digest_len; ++i) {
        out[i * 2] = hex[digest[i] >> 4];
        out[i * 2 + 1] = hex[digest[i] & 15];
    }
    out[64] = 0;
    EVP_MD_CTX_free(ctx);
}

static void write_file(const char *path, const void *data, size_t len, mode_t mode) {
    int fd = open(path, O_WRONLY | O_CREAT | O_TRUNC | O_CLOEXEC, mode);
    CHECK(fd >= 0);
    CHECK(write(fd, data, len) == (ssize_t)len);
    CHECK(close(fd) == 0);
}

static void expect_file(const char *path, const char *expected) {
    char buf[64] = "";
    int fd = open(path, O_RDONLY | O_CLOEXEC);
    CHECK(fd >= 0);
    ssize_t n = read(fd, buf, sizeof buf - 1);
    CHECK(n >= 0);
    buf[n] = 0;
    close(fd);
    CHECK(strcmp(buf, expected) == 0);
}

static unsigned char file_byte(const char *path, off_t offset) {
    int fd = open(path, O_RDONLY | O_CLOEXEC);
    CHECK(fd >= 0);
    unsigned char byte = 0;
    CHECK(pread(fd, &byte, 1, offset) == 1);
    close(fd);
    return byte;
}

int main(void) {
    alarm(20);
    char root[] = "/tmp/qtpatch-XXXXXX";
    CHECK(mkdtemp(root));
    char dir[8192], tdir[8192], target[8192], orig[8192], patched[8192];
    char prefs[8192], state[8192], fake_sv[8192], svlog[8192];
    snprintf(dir, sizeof dir, "%s/patch", root);
    snprintf(tdir, sizeof tdir, "%s/target", root);
    CHECK(mkdir(dir, 0755) == 0 && mkdir(tdir, 0755) == 0);
    snprintf(target, sizeof target, "%s/libQtCarUtils.so.1.0.0", tdir);
    snprintf(orig, sizeof orig, "%s/libQtCarUtils.so.1.0.0.orig", dir);
    snprintf(patched, sizeof patched, "%s/libQtCarUtils.so.1.0.0", dir);
    snprintf(prefs, sizeof prefs, "%s/carplay_qt_patch", root);
    snprintf(state, sizeof state, "%s/qtpatch.state", root);

    unsigned char original[64];
    for (size_t i = 0; i < sizeof original; ++i) original[i] = (unsigned char)(i * 3 + 1);
    const unsigned char prologue[10] = {0x41, 0x57, 0x41, 0x56, 0x41, 0x55, 0x41, 0x54, 0x55, 0x53};
    memcpy(original + 16, prologue, sizeof prologue);
    write_file(target, original, sizeof original, 0644);
    char sha[65];
    sha256_hex(original, sizeof original, sha);

    snprintf(fake_target, sizeof fake_target, "%s", target);
    snprintf(fake_patched, sizeof fake_patched, "%s", patched);
    setenv("ALLPLAY_QT_PATCH_TARGET", target, 1);
    setenv("ALLPLAY_QT_PATCH_DIR", dir, 1);
    setenv("ALLPLAY_QT_PATCH_PREFS", prefs, 1);
    setenv("ALLPLAY_ROOTD_QT_PATCH", state, 1);
    snprintf(fake_sv, sizeof fake_sv, "%s/fake-sv", root);
    snprintf(svlog, sizeof svlog, "%s/sv.log", root);
    char script[9000];
    snprintf(script, sizeof script,
             "#!/bin/sh\nprintf '%%s\\n' \"$*\" >> '%s'\nexit 0\n", svlog);
    write_file(fake_sv, script, strlen(script), 0755);
    setenv("ALLPLAY_QT_PATCH_SV", fake_sv, 1);
    setenv("ALLPLAY_QT_PATCH_TEST_SKIP_VERIFY", "1", 1);
    setenv("ALLPLAY_QT_PATCH_SHA256", sha, 1);
    setenv("ALLPLAY_QT_PATCH_OFFSET", "16", 1);
    setenv("ALLPLAY_QT_PATCH_SIZE", "64", 1);

    // First run defaults to enabled.  The original library must stay untouched.
    CHECK(rootd_qt_patch_init());
    CHECK(fake_mounted);
    CHECK(file_byte(target, 16) == 0x41);
    CHECK(file_byte(orig, 16) == 0x41);
    CHECK(file_byte(patched, 16) == 0xC3);
    CHECK(file_byte(patched, 17) == 0x57);
    expect_file(prefs, "v1 1\n");
    expect_file(state, "v1 1\n");

    // Turning off restores the original view and persists the choice.
    CHECK(rootd_qt_patch_set(false));
    CHECK(!fake_mounted);
    expect_file(prefs, "v1 0\n");
    expect_file(state, "v1 0\n");
    CHECK(rootd_qt_patch_init());
    CHECK(!fake_mounted);
    expect_file(state, "v1 0\n");

    // Turning on again reuses the verified patched copy.
    CHECK(rootd_qt_patch_set(true));
    CHECK(fake_mounted);
    CHECK(file_byte(patched, 16) == 0xC3);
    expect_file(prefs, "v1 1\n");
    expect_file(state, "v1 1\n");
    CHECK(rootd_qt_patch_restart());
    {
        char logbuf[512] = "";
        int lf = open(svlog, O_RDONLY | O_CLOEXEC);
        CHECK(lf >= 0);
        ssize_t ln = read(lf, logbuf, sizeof logbuf - 1);
        CHECK(ln > 0);
        logbuf[ln] = 0;
        close(lf);
        CHECK(strcmp(logbuf, "restart qtcar-carserver\nrestart qtcar-vehicle\nrestart qtcar\n") == 0);
    }

    // A failed mount keeps the previous state, so the UI can time out/retry.
    CHECK(rootd_qt_patch_set(false));
    fail_mount = true;
    CHECK(!rootd_qt_patch_set(true));
    CHECK(!fake_mounted);
    expect_file(state, "v1 0\n");
    fail_mount = false;
    CHECK(rootd_qt_patch_set(true));
    CHECK(fake_mounted);

    // An unexpected foreign mount is never unmounted or overwritten.
    CHECK(rootd_qt_patch_set(false));
    fake_other_mount = true;
    CHECK(!rootd_qt_patch_set(true));
    CHECK(!rootd_qt_patch_init());
    expect_file(state, "v1 -1\n");
    fake_other_mount = false;

    // Wrong library version is rejected with state "unavailable".
    CHECK(rootd_qt_patch_set(false));
    CHECK(unlink(orig) == 0 && unlink(patched) == 0);
    unsigned char corrupt[64];
    memcpy(corrupt, original, sizeof corrupt);
    corrupt[0] ^= 0xff;
    write_file(target, corrupt, sizeof corrupt, 0644);
    write_file(prefs, "v1 1\n", 6, 0644);
    CHECK(!rootd_qt_patch_init());
    CHECK(!fake_mounted);
    expect_file(state, "v1 -1\n");
    CHECK(file_byte(target, 16) == 0x41);

    // Restart is refused while the patch state is unavailable.
    CHECK(!rootd_qt_patch_restart());

    unlink(fake_sv);
    unlink(svlog);
    unlink(prefs);
    unlink(state);
    unlink(orig);
    unlink(patched);
    unlink(target);
    rmdir(dir);
    rmdir(tdir);
    rmdir(root);
    puts("PASS QtCar restart patch creation, mount state, persistence and version checks");
    return 0;
}