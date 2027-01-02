#define _GNU_SOURCE
#include "rootd_prefs.h"

#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <sys/stat.h>
#include <unistd.h>

#define CHECK(x) do { if (!(x)) { \
    fprintf(stderr, "prefs test failure at line %d: %s\n", __LINE__, #x); \
    exit(1); } } while (0)

int main(void) {
    char dir[] = "/tmp/allplay-prefs-XXXXXX";
    CHECK(mkdtemp(dir) && !chdir(dir));
    RootdPrefs p = {-1, -1, -1, -1};
    CHECK(!rootd_prefs_load("prefs", &p));
    CHECK(rootd_prefs_save("prefs", &p));
    RootdPrefs loaded;
    CHECK(rootd_prefs_load("prefs", &loaded));
    CHECK(loaded.bluetooth == -1 && loaded.hotspot == -1 &&
          loaded.va_block == -1 && loaded.sim_share == -1);
    struct stat st;
    CHECK(!stat("prefs", &st) && S_ISREG(st.st_mode) && (st.st_mode & 0777) == 0644);

    RootdPrefs on = {1, 0, 1, 1};
    CHECK(rootd_prefs_save("prefs", &on));
    CHECK(rootd_prefs_load("prefs", &loaded));
    CHECK(loaded.bluetooth == 1 && loaded.hotspot == 0 &&
          loaded.va_block == 1 && loaded.sim_share == 1);

    // Malformed, group-writable, symlink and out-of-range records are ignored.
    FILE *f = fopen("bad", "w");
    CHECK(f && fputs("v1 1 0 2 1\n", f) > 0 && !fclose(f));
    CHECK(!rootd_prefs_load("bad", &loaded));
    f = fopen("bad", "w");
    CHECK(f && fputs("v1 1 0 1 1", f) > 0 && !fclose(f));
    CHECK(!rootd_prefs_load("bad", &loaded));
    CHECK(!chmod("prefs", 0664));
    CHECK(!rootd_prefs_load("prefs", &loaded));
    CHECK(!chmod("prefs", 0644) && !symlink("prefs", "link"));
    CHECK(!rootd_prefs_load("link", &loaded));
    RootdPrefs invalid = {2, 0, 0, 0};
    CHECK(!rootd_prefs_save("prefs2", &invalid));
    CHECK(unlink("prefs") == 0 && unlink("bad") == 0 && unlink("link") == 0);
    CHECK(chdir("/") == 0 && rmdir(dir) == 0);
    puts("PASS rootd switch preferences");
    return 0;
}
