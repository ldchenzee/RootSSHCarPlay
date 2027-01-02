// Independent OTA guard for the CarPlay "屏蔽 OTA 更新" switch.
//
// rootd writes the persistent switch file and keeps the /etc/hosts overlay.
// This detached process makes the block hold even while rootd/QtCar restarts:
//   * resolves the OTA domains through local dnsmasq and rejects TCP 80/443
//     from the updater uid to those IPv4/IPv6 addresses (iptables/ip6tables);
//   * keeps zen-updater stopped, clears pending update files and update UI
//     keys while the switch is on;
//   * removes its firewall rules and starts zen-updater again when switched off.
// It never touches the spare update partition.
#define _GNU_SOURCE
#include "rootd_ota_domains.h"
#include "rootd_prefs.h"

#include <arpa/inet.h>
#include <ctype.h>
#include <errno.h>
#include <fcntl.h>
#include <glob.h>
#include <netinet/in.h>
#include <poll.h>
#include <pwd.h>
#include <signal.h>
#include <stdarg.h>
#include <stdbool.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <strings.h>
#include <sys/file.h>
#include <sys/stat.h>
#include <sys/types.h>
#include <sys/wait.h>
#include <time.h>
#include <unistd.h>

#define CHAIN "ALLPLAY_OTA_BLOCK"
#define LOG_LIMIT_BYTES 65536
#define MAX_IPS 48
#define FIREWALL_REFRESH_MS 10000LL
#define UI_REFRESH_MS 30000LL
#define LOOP_INTERVAL_MS 1000LL
#define NSLOOKUP_TIMEOUT_MS 1200
#define TOOL_TIMEOUT_MS 2500

typedef struct {
    char prefs[512];
    char runtime[256];
    char lock[512];
    char pidfile[512];
    char stopped[512];
    char logfile[512];
    char iptables[512];
    char ip6tables[512];
    char sv[512];
    char nslookup[512];
    char spool[512];
    char setlocaldv[512];
    char lv[512];
    uid_t uid;
} Guard;

typedef struct {
    char v4[MAX_IPS][INET_ADDRSTRLEN];
    int n4;
    char v6[MAX_IPS][INET6_ADDRSTRLEN];
    int n6;
} IpList;

typedef struct {
    char last_sig4[2048];
    char last_sig6[2048];
    bool was_on;
    bool cleanup_pending;
    long long next_fw;
    long long next_ui;
    bool warned_ui;
} GuardState;

static volatile sig_atomic_t running = 1;
static FILE *log_stream;

static void on_signal(int sig) {
    (void)sig;
    running = 0;
}

static long long now_ms(void) {
    struct timespec ts;
    clock_gettime(CLOCK_MONOTONIC, &ts);
    return (long long)ts.tv_sec * 1000 + ts.tv_nsec / 1000000;
}

static void log_line(const char *fmt, ...) {
    char stamp[32];
    time_t t = time(NULL);
    struct tm tm;
    localtime_r(&t, &tm);
    strftime(stamp, sizeof stamp, "%Y-%m-%d %H:%M:%S", &tm);
    FILE *f = log_stream ? log_stream : stderr;
    fprintf(f, "%s allplay-ota-guard: ", stamp);
    va_list ap;
    va_start(ap, fmt);
    vfprintf(f, fmt, ap);
    va_end(ap);
    fputc('\n', f);
    fflush(f);
}

static void open_log(const Guard *g) {
    struct stat st;
    if (!stat(g->logfile, &st) && S_ISREG(st.st_mode) && st.st_size > LOG_LIMIT_BYTES) {
        char old[600];
        snprintf(old, sizeof old, "%s.1", g->logfile);
        rename(g->logfile, old);
    }
    log_stream = fopen(g->logfile, "ae");
    if (!log_stream) log_stream = stderr;
}

static void env_path(const char *name, const char *fallback, char *out, size_t cap) {
    const char *v = getenv(name);
    snprintf(out, cap, "%s", v && *v ? v : fallback);
}

static void load_config(Guard *g) {
    memset(g, 0, sizeof *g);
    env_path("ALLPLAY_SWITCH_PREFS_FILE", "/home/car/allplay/carplay_switches",
             g->prefs, sizeof g->prefs);
    env_path("ALLPLAY_OTA_GUARD_RUNTIME_DIR", "/run", g->runtime, sizeof g->runtime);
    snprintf(g->lock, sizeof g->lock, "%s/allplay-ota-guard.lock", g->runtime);
    snprintf(g->pidfile, sizeof g->pidfile, "%s/allplay-ota-guard.pid", g->runtime);
    snprintf(g->stopped, sizeof g->stopped, "%s/allplay-ota-guard.stopped", g->runtime);
    env_path("ALLPLAY_OTA_GUARD_LOG", "/home/car/allplay/ota-guard.log",
             g->logfile, sizeof g->logfile);
    env_path("ALLPLAY_OTA_GUARD_IPTABLES", "/usr/sbin/iptables",
             g->iptables, sizeof g->iptables);
    env_path("ALLPLAY_OTA_GUARD_IP6TABLES", "/usr/sbin/ip6tables",
             g->ip6tables, sizeof g->ip6tables);
    env_path("ALLPLAY_OTA_GUARD_SV", "/sbin/sv", g->sv, sizeof g->sv);
    env_path("ALLPLAY_OTA_GUARD_NSLOOKUP", "/usr/bin/nslookup",
             g->nslookup, sizeof g->nslookup);
    env_path("ALLPLAY_OTA_GUARD_SPOOL", "/var/spool/zen-updater",
             g->spool, sizeof g->spool);
    env_path("ALLPLAY_OTA_GUARD_SET_LOCAL_DV", "/usr/local/bin/set-local-dv",
             g->setlocaldv, sizeof g->setlocaldv);
    env_path("ALLPLAY_OTA_GUARD_LV", "/usr/local/bin/lv", g->lv, sizeof g->lv);
    const char *uid_override = getenv("ALLPLAY_OTA_GUARD_UPDATER_UID");
    if (uid_override && *uid_override) {
        char *end = NULL;
        errno = 0;
        unsigned long v = strtoul(uid_override, &end, 10);
        g->uid = (!errno && end && *end == 0 && v > 0) ? (uid_t)v : (uid_t)-1;
    } else {
        const struct passwd *pw = getpwnam("updater");
        g->uid = pw ? pw->pw_uid : (uid_t)-1;
    }
}

// Run one argv without a shell. Captures stdout when out != NULL.
static int run_cmd(char *const argv[], char *out, size_t cap, int timeout_ms) {
    int pipes[2] = {-1, -1};
    if (out && cap) {
        if (pipe2(pipes, O_CLOEXEC) != 0) return -1;
    }
    pid_t pid = fork();
    if (pid < 0) {
        if (pipes[0] >= 0) close(pipes[0]);
        if (pipes[1] >= 0) close(pipes[1]);
        return -1;
    }
    if (pid == 0) {
        int devnull = open("/dev/null", O_RDWR);
        if (out && cap) {
            dup2(pipes[1], STDOUT_FILENO);
            close(pipes[0]);
            close(pipes[1]);
            if (devnull >= 0) dup2(devnull, STDERR_FILENO);
        } else if (devnull >= 0) {
            dup2(devnull, STDOUT_FILENO);
            dup2(devnull, STDERR_FILENO);
        }
        if (devnull > STDERR_FILENO) close(devnull);
        execv(argv[0], argv);
        _exit(127);
    }
    if (pipes[1] >= 0) close(pipes[1]);
    if (out && cap) out[0] = 0;
    if (pipes[0] >= 0) {
        int flags = fcntl(pipes[0], F_GETFL, 0);
        if (flags >= 0) fcntl(pipes[0], F_SETFL, flags | O_NONBLOCK);
    }

    size_t used = 0;
    long long deadline = now_ms() + timeout_ms;
    int status = 0;
    bool exited = false, timed_out = false;
    for (;;) {
        if (out && cap && pipes[0] >= 0) {
            char buf[1024];
            for (;;) {
                ssize_t n = read(pipes[0], buf, sizeof buf);
                if (n > 0) {
                    if (used + 1 < cap) {
                        size_t room = cap - 1 - used;
                        size_t take = (size_t)n < room ? (size_t)n : room;
                        memcpy(out + used, buf, take);
                        used += take;
                        out[used] = 0;
                    }
                } else if (n == 0) {
                    close(pipes[0]);
                    pipes[0] = -1;
                    break;
                } else if (errno != EAGAIN && errno != EWOULDBLOCK && errno != EINTR) {
                    close(pipes[0]);
                    pipes[0] = -1;
                    break;
                } else {
                    break;
                }
            }
        }
        pid_t r = waitpid(pid, &status, WNOHANG);
        if (r == pid) { exited = true; break; }
        if (r < 0 && errno != EINTR) { timed_out = true; break; }
        if (now_ms() >= deadline) {
            kill(pid, SIGKILL);
            while (waitpid(pid, &status, 0) < 0 && errno == EINTR) {}
            timed_out = true;
            break;
        }
        if (out && cap && pipes[0] >= 0) {
            struct pollfd pfd = {pipes[0], POLLIN, 0};
            poll(&pfd, 1, 20);
        } else {
            usleep(10000);
        }
    }
    if (out && cap && pipes[0] >= 0) {
        char buf[1024];
        for (;;) {
            ssize_t n = read(pipes[0], buf, sizeof buf);
            if (n > 0) {
                if (used + 1 < cap) {
                    size_t room = cap - 1 - used;
                    size_t take = (size_t)n < room ? (size_t)n : room;
                    memcpy(out + used, buf, take);
                    used += take;
                    out[used] = 0;
                }
            } else if (n == 0 || (errno != EAGAIN && errno != EWOULDBLOCK && errno != EINTR)) {
                break;
            }
        }
        close(pipes[0]);
    }
    if (!exited || timed_out) return -1;
    if (WIFEXITED(status)) return WEXITSTATUS(status);
    return -1;
}

static int run_tool(const char *tool, char *const args[], char *out, size_t cap, int timeout_ms) {
    char *argv[32];
    size_t i = 0;
    argv[i++] = (char *)tool;
    for (size_t j = 0; args && args[j] && i + 1 < sizeof argv / sizeof argv[0]; ++j)
        argv[i++] = args[j];
    argv[i] = NULL;
    return run_cmd(argv, out, cap, timeout_ms);
}

static bool file_exists_regular(const char *path) {
    struct stat st;
    return lstat(path, &st) == 0 && !S_ISDIR(st.st_mode);
}

static bool stopped_marker(const Guard *g) {
    return file_exists_regular(g->stopped);
}

static bool write_stopped_marker(const Guard *g) {
    int fd = open(g->stopped, O_WRONLY | O_CREAT | O_TRUNC | O_CLOEXEC, 0644);
    if (fd < 0) return false;
    bool ok = write(fd, "1\n", 2) == 2;
    if (close(fd) != 0) ok = false;
    return ok;
}

static void add_ip(IpList *list, const char *token) {
    char buf[128];
    snprintf(buf, sizeof buf, "%s", token);
    char *hash = strchr(buf, '#');
    if (hash) *hash = 0;
    char *pct = strchr(buf, '%');
    if (pct) *pct = 0;
    if (!buf[0]) return;

    struct in_addr a4;
    if (inet_pton(AF_INET, buf, &a4) == 1) {
        uint32_t host = ntohl(a4.s_addr);
        if (host == 0 || (host >> 24) == 127) return;
        char canonical[INET_ADDRSTRLEN];
        if (!inet_ntop(AF_INET, &a4, canonical, sizeof canonical)) return;
        for (int i = 0; i < list->n4; ++i)
            if (!strcmp(list->v4[i], canonical)) return;
        if (list->n4 < MAX_IPS)
            memcpy(list->v4[list->n4++], canonical, strlen(canonical) + 1);
        return;
    }
    struct in6_addr a6;
    if (inet_pton(AF_INET6, buf, &a6) == 1) {
        if (IN6_IS_ADDR_LOOPBACK(&a6) || IN6_IS_ADDR_UNSPECIFIED(&a6) ||
            IN6_IS_ADDR_LINKLOCAL(&a6) || IN6_IS_ADDR_MULTICAST(&a6)) return;
        char canonical[INET6_ADDRSTRLEN];
        if (!inet_ntop(AF_INET6, &a6, canonical, sizeof canonical)) return;
        for (int i = 0; i < list->n6; ++i)
            if (!strcmp(list->v6[i], canonical)) return;
        if (list->n6 < MAX_IPS)
            memcpy(list->v6[list->n6++], canonical, strlen(canonical) + 1);
    }
}

static void parse_nslookup(IpList *list, char *text) {
    char *save = NULL;
    for (char *line = strtok_r(text, "\r\n", &save); line;
         line = strtok_r(NULL, "\r\n", &save)) {
        if (!strstr(line, "Address")) continue;
        char *tok_save = NULL;
        for (char *tok = strtok_r(line, " \t", &tok_save); tok;
             tok = strtok_r(NULL, " \t", &tok_save)) {
            add_ip(list, tok);
        }
    }
}

static int cmp_ipstr(const void *a, const void *b) {
    return strcmp((const char *)a, (const char *)b);
}

typedef struct {
    pid_t pid;
    int fd;
    char *out;
    size_t used;
} DnsQuery;

// Ask local dnsmasq for all OTA names in parallel. Serial nslookup calls took
// ~6 seconds on the head unit and delayed a switch change.
static void resolve_ota_ips(const Guard *g, IpList *list) {
    memset(list, 0, sizeof *list);
    const size_t count = ROOTD_BLOCKED_DOMAIN_COUNT;
    DnsQuery *queries = calloc(count, sizeof *queries);
    if (!queries) return;
    for (size_t i = 0; i < count; ++i) {
        queries[i].pid = -1;
        queries[i].fd = -1;
        queries[i].out = calloc(1, 4096);
        if (!queries[i].out) continue;
        int p[2];
        if (pipe2(p, O_CLOEXEC) != 0) continue;
        pid_t pid = fork();
        if (pid < 0) {
            close(p[0]);
            close(p[1]);
            continue;
        }
        if (pid == 0) {
            dup2(p[1], STDOUT_FILENO);
            int devnull = open("/dev/null", O_WRONLY);
            if (devnull >= 0) dup2(devnull, STDERR_FILENO);
            close(p[0]);
            close(p[1]);
            char *argv[] = {(char *)g->nslookup, (char *)rootd_blocked_domains[i],
                            (char *)"127.0.0.1", NULL};
            execv(argv[0], argv);
            _exit(127);
        }
        close(p[1]);
        int flags = fcntl(p[0], F_GETFL, 0);
        if (flags >= 0) fcntl(p[0], F_SETFL, flags | O_NONBLOCK);
        queries[i].pid = pid;
        queries[i].fd = p[0];
    }

    long long deadline = now_ms() + NSLOOKUP_TIMEOUT_MS;
    for (;;) {
        struct pollfd pfds[64];
        int map[64];
        nfds_t nfds = 0;
        bool open = false;
        for (size_t i = 0; i < count && nfds < 64; ++i) {
            if (queries[i].fd >= 0) {
                open = true;
                pfds[nfds].fd = queries[i].fd;
                pfds[nfds].events = POLLIN;
                pfds[nfds].revents = 0;
                map[nfds++] = (int)i;
            }
        }
        if (!open) break;
        long long left = deadline - now_ms();
        if (left <= 0) break;
        int pr = poll(pfds, nfds, left > 50 ? 50 : (int)left);
        if (pr > 0) {
            for (nfds_t k = 0; k < nfds; ++k) {
                if (!(pfds[k].revents & (POLLIN | POLLHUP | POLLERR))) continue;
                DnsQuery *q = &queries[map[k]];
                char buf[1024];
                for (;;) {
                    ssize_t n = read(q->fd, buf, sizeof buf);
                    if (n > 0) {
                        if (q->used < 4095) {
                            size_t room = 4095 - q->used;
                            size_t take = (size_t)n < room ? (size_t)n : room;
                            memcpy(q->out + q->used, buf, take);
                            q->used += take;
                            q->out[q->used] = 0;
                        }
                    } else if (n == 0) {
                        close(q->fd);
                        q->fd = -1;
                        break;
                    } else if (errno != EAGAIN && errno != EWOULDBLOCK && errno != EINTR) {
                        close(q->fd);
                        q->fd = -1;
                        break;
                    } else {
                        break;
                    }
                }
            }
        }
    }

    for (size_t i = 0; i < count; ++i) {
        DnsQuery *q = &queries[i];
        if (q->pid > 0) {
            int status;
            pid_t r = waitpid(q->pid, &status, WNOHANG);
            if (r == 0) {
                kill(q->pid, SIGKILL);
                while (waitpid(q->pid, &status, 0) < 0 && errno == EINTR) {}
            } else if (r < 0) {
                while (waitpid(q->pid, &status, 0) < 0 && errno == EINTR) {}
            }
        }
        if (q->fd >= 0) close(q->fd);
        if (q->out && q->out[0]) parse_nslookup(list, q->out);
        free(q->out);
    }
    free(queries);
    if (list->n4 > 1) qsort(list->v4, (size_t)list->n4, sizeof list->v4[0], cmp_ipstr);
    if (list->n6 > 1) qsort(list->v6, (size_t)list->n6, sizeof list->v6[0], cmp_ipstr);
}

static bool chain_rules(const Guard *g, const char *tool, bool *exists, int *rules) {
    (void)g;
    char out[16384] = {0};
    char *args[] = {(char *)"-S", (char *)CHAIN, NULL};
    int rc = run_tool(tool, args, out, sizeof out, TOOL_TIMEOUT_MS);
    if (exists) *exists = false;
    if (rules) *rules = 0;
    if (rc != 0) return false;
    if (exists) *exists = true;
    int count = 0;
    size_t plen = strlen("-A " CHAIN " ");
    char *save = NULL;
    for (char *line = strtok_r(out, "\r\n", &save); line;
         line = strtok_r(NULL, "\r\n", &save)) {
        if (!strncmp(line, "-A " CHAIN " ", plen)) ++count;
    }
    if (rules) *rules = count;
    return true;
}

static bool chain_exists(const Guard *g, const char *tool) {
    bool exists = false;
    chain_rules(g, tool, &exists, NULL);
    return exists;
}

static bool ensure_chain_jump(const Guard *g, const char *tool) {
    bool exists = false;
    chain_rules(g, tool, &exists, NULL);
    if (!exists) {
        char *create[] = {(char *)"-N", (char *)CHAIN, NULL};
        if (run_tool(tool, create, NULL, 0, TOOL_TIMEOUT_MS) != 0) {
            log_line("%s: cannot create chain %s", tool, CHAIN);
            return false;
        }
    }
    char *check[] = {(char *)"-C", (char *)"OUTPUT", (char *)"-j", (char *)CHAIN, NULL};
    if (run_tool(tool, check, NULL, 0, TOOL_TIMEOUT_MS) != 0) {
        char *insert[] = {(char *)"-I", (char *)"OUTPUT", (char *)"1",
                          (char *)"-j", (char *)CHAIN, NULL};
        if (run_tool(tool, insert, NULL, 0, TOOL_TIMEOUT_MS) != 0) {
            log_line("%s: cannot attach OUTPUT jump to %s", tool, CHAIN);
            return false;
        }
    }
    return true;
}

static bool fw_apply_family(const Guard *g, const char *tool, const IpList *ips,
                            bool ipv6, char *last_sig, size_t sigcap) {
    const int count = ipv6 ? ips->n6 : ips->n4;
    if (g->uid == (uid_t)-1 || count <= 0) return false;

    char sig[2048];
    int off = snprintf(sig, sizeof sig, "%lu", (unsigned long)g->uid);
    for (int i = 0; i < count && off > 0 && (size_t)off < sizeof sig; ++i) {
        const char *ip = ipv6 ? ips->v6[i] : ips->v4[i];
        off += snprintf(sig + off, sizeof sig - (size_t)off, ",%s", ip);
    }
    if (off <= 0 || (size_t)off >= sizeof sig) return false;

    if (!ensure_chain_jump(g, tool)) return false;
    bool exists = false;
    int current = 0;
    chain_rules(g, tool, &exists, &current);
    bool need = strcmp(sig, last_sig) != 0 || current != count;
    if (!need) return true;

    char *flush[] = {(char *)"-F", (char *)CHAIN, NULL};
    if (run_tool(tool, flush, NULL, 0, TOOL_TIMEOUT_MS) != 0) {
        log_line("%s: flush %s failed", tool, CHAIN);
        return false;
    }
    const char *suffix = ipv6 ? "/128" : "/32";
    char uidbuf[32];
    snprintf(uidbuf, sizeof uidbuf, "%lu", (unsigned long)g->uid);
    bool all_ok = true;
    for (int i = 0; i < count; ++i) {
        const char *ip = ipv6 ? ips->v6[i] : ips->v4[i];
        char cidr[80];
        snprintf(cidr, sizeof cidr, "%s%s", ip, suffix);
        char *args[] = {
            (char *)"-A", (char *)CHAIN,
            (char *)"-m", (char *)"owner", (char *)"--uid-owner", uidbuf,
            (char *)"-d", cidr,
            (char *)"-p", (char *)"tcp",
            (char *)"-m", (char *)"multiport", (char *)"--dports", (char *)"80,443",
            (char *)"-j", (char *)"REJECT", (char *)"--reject-with", (char *)"tcp-reset",
            NULL,
        };
        if (run_tool(tool, args, NULL, 0, TOOL_TIMEOUT_MS) != 0) {
            log_line("%s: add rule for %s failed", tool, cidr);
            all_ok = false;
            break;
        }
    }
    if (!all_ok) {
        last_sig[0] = 0;
        return false;
    }
    snprintf(last_sig, sigcap, "%s", sig);
    log_line("%s: blocked %d %s OTA address(es) for uid %lu", tool, count,
             ipv6 ? "IPv6" : "IPv4", (unsigned long)g->uid);
    return true;
}

static bool fw_cleanup_family(const Guard *g, const char *tool) {
    for (int i = 0; i < 16; ++i) {
        char *check[] = {(char *)"-C", (char *)"OUTPUT", (char *)"-j", (char *)CHAIN, NULL};
        if (run_tool(tool, check, NULL, 0, TOOL_TIMEOUT_MS) != 0) break;
        char *del[] = {(char *)"-D", (char *)"OUTPUT", (char *)"-j", (char *)CHAIN, NULL};
        if (run_tool(tool, del, NULL, 0, TOOL_TIMEOUT_MS) != 0) break;
    }
    if (chain_exists(g, tool)) {
        char *flush[] = {(char *)"-F", (char *)CHAIN, NULL};
        run_tool(tool, flush, NULL, 0, TOOL_TIMEOUT_MS);
        char *delchain[] = {(char *)"-X", (char *)CHAIN, NULL};
        run_tool(tool, delchain, NULL, 0, TOOL_TIMEOUT_MS);
    }
    return chain_exists(g, tool);
}

static bool cleanup_firewall(const Guard *g) {
    bool remain4 = fw_cleanup_family(g, g->iptables);
    bool remain6 = fw_cleanup_family(g, g->ip6tables);
    return remain4 || remain6;
}

static bool updater_running(const Guard *g) {
    char out[2048] = {0};
    char *args[] = {(char *)"status", (char *)"zen-updater", NULL};
    run_tool(g->sv, args, out, sizeof out, TOOL_TIMEOUT_MS);
    return !strncmp(out, "run:", 4);
}

static void sv_stop_updater(const Guard *g) {
    char *args[] = {(char *)"stop", (char *)"zen-updater", NULL};
    int rc = run_tool(g->sv, args, NULL, 0, 10000);
    log_line("stopped zen-updater rc=%d", rc);
}

static bool sv_start_updater(const Guard *g) {
    char *args[] = {(char *)"start", (char *)"zen-updater", NULL};
    int rc = run_tool(g->sv, args, NULL, 0, 10000);
    log_line("started zen-updater rc=%d", rc);
    return rc == 0;
}

static bool spool_dirty(const Guard *g) {
    char path[768];
    const char *patterns[] = {"crit-data-*", "pending-command-*",
                              "http_header_for_stream-*", "staged/*", "handshake-response"};
    for (size_t i = 0; i < sizeof patterns / sizeof patterns[0]; ++i) {
        snprintf(path, sizeof path, "%s/%s", g->spool, patterns[i]);
        glob_t gl;
        if (glob(path, 0, NULL, &gl) != 0) continue;
        bool found = false;
        for (size_t j = 0; j < gl.gl_pathc; ++j)
            if (file_exists_regular(gl.gl_pathv[j])) found = true;
        globfree(&gl);
        if (found) return true;
    }
    return false;
}

static void clear_spool(const Guard *g) {
    char path[768];
    const char *patterns[] = {"crit-data-*", "pending-command-*",
                              "http_header_for_stream-*", "staged/*", "handshake-response"};
    for (size_t i = 0; i < sizeof patterns / sizeof patterns[0]; ++i) {
        snprintf(path, sizeof path, "%s/%s", g->spool, patterns[i]);
        glob_t gl;
        if (glob(path, 0, NULL, &gl) != 0) continue;
        for (size_t j = 0; j < gl.gl_pathc; ++j) {
            struct stat st;
            if (!lstat(gl.gl_pathv[j], &st) && !S_ISDIR(st.st_mode))
                unlink(gl.gl_pathv[j]);
        }
        globfree(&gl);
    }
    snprintf(path, sizeof path, "%s/updater-state", g->spool);
    int fd = open(path, O_WRONLY | O_CREAT | O_TRUNC | O_CLOEXEC, 0644);
    if (fd >= 0) {
        bool ok = write(fd, "QUIESCENT", 9) == 9;
        if (close(fd) != 0) ok = false;
        if (!ok) log_line("cannot write %s", path);
    }
}

// Remember a missing UI helper across the daemon lifetime.
static bool g_ui_warned;
static void clear_ui_checked(const Guard *g) {
    int rc1, rc2;
    char *v1[] = {(char *)"CenterDisplay", (char *)"GUI_softwareUpdateVersion", (char *)"", NULL};
    rc1 = run_tool(g->setlocaldv, v1, NULL, 0, TOOL_TIMEOUT_MS);
    char *v2[] = {(char *)"CenterDisplay", (char *)"GUI_softwareUpdateAvailable",
                  (char *)"false", NULL};
    rc2 = run_tool(g->setlocaldv, v2, NULL, 0, TOOL_TIMEOUT_MS);
    if ((rc1 != 0 || rc2 != 0) && !g_ui_warned) {
        log_line("update UI cleanup rc=%d/%d (set-local-dv unavailable?)", rc1, rc2);
        g_ui_warned = true;
    }
}

static bool trimmed_value(const char *in, char *out, size_t cap) {
    char buf[256];
    snprintf(buf, sizeof buf, "%s", in ? in : "");
    char *p = buf;
    while (*p && isspace((unsigned char)*p)) ++p;
    char *end = p + strlen(p);
    while (end > p && isspace((unsigned char)end[-1])) --end;
    *end = 0;
    size_t n = strlen(p);
    if (n >= 2 && p[0] == '"' && p[n - 1] == '"') {
        p[n - 1] = 0;
        ++p;
    }
    snprintf(out, cap, "%s", p);
    return out[0] != 0;
}

static void check_ui_state(const Guard *g) {
    char out[512] = {0};
    char *v1[] = {(char *)"GUI_softwareUpdateVersion", NULL};
    run_tool(g->lv, v1, out, sizeof out, TOOL_TIMEOUT_MS);
    char value[256];
    if (trimmed_value(out, value, sizeof value)) {
        clear_ui_checked(g);
        return;
    }
    out[0] = 0;
    char *v2[] = {(char *)"GUI_softwareUpdateAvailable", NULL};
    run_tool(g->lv, v2, out, sizeof out, TOOL_TIMEOUT_MS);
    if (trimmed_value(out, value, sizeof value) &&
        strcasecmp(value, "false") && strcmp(value, "0")) {
        clear_ui_checked(g);
    }
}

static void clear_update_state(const Guard *g, bool stop_service) {
    if (stop_service && updater_running(g)) sv_stop_updater(g);
    clear_spool(g);
    clear_ui_checked(g);
    if (!write_stopped_marker(g)) log_line("cannot write %s", g->stopped);
}

static void reconcile(const Guard *g, GuardState *st, bool force) {
    RootdPrefs prefs;
    bool desired = rootd_prefs_load(g->prefs, &prefs) && prefs.va_block == 1;
    if (desired) {
        bool transition = !st->was_on;
        if (transition) {
            log_line("OTA block on requested");
            clear_update_state(g, true);
            st->last_sig4[0] = 0;
            st->last_sig6[0] = 0;
            st->next_ui = now_ms() + UI_REFRESH_MS;
        } else {
            if (updater_running(g)) {
                log_line("zen-updater restarted; stopping it again");
                clear_update_state(g, true);
            } else if (spool_dirty(g)) {
                log_line("update spool repopulated; clearing it");
                clear_spool(g);
                clear_ui_checked(g);
            }
            if (g->uid != (uid_t)-1 && now_ms() >= st->next_ui) {
                check_ui_state(g);
                st->next_ui = now_ms() + UI_REFRESH_MS;
            }
        }
        if (force || transition || now_ms() >= st->next_fw) {
            IpList ips;
            resolve_ota_ips(g, &ips);
            if (ips.n4 > 0) {
                fw_apply_family(g, g->iptables, &ips, false, st->last_sig4, sizeof st->last_sig4);
            } else if (transition) {
                log_line("no IPv4 OTA address resolved; hosts+updater block stays active");
            }
            if (ips.n6 > 0) {
                fw_apply_family(g, g->ip6tables, &ips, true, st->last_sig6, sizeof st->last_sig6);
            }
            st->next_fw = now_ms() + FIREWALL_REFRESH_MS;
        }
        st->was_on = true;
        return;
    }

    if (!st->was_on && !st->cleanup_pending && !stopped_marker(g)) return;
    bool had = st->was_on || stopped_marker(g) ||
               chain_exists(g, g->iptables) || chain_exists(g, g->ip6tables);
    bool remaining = cleanup_firewall(g);
    if (remaining) {
        if (!st->cleanup_pending) log_line("firewall cleanup incomplete; will retry");
        st->cleanup_pending = true;
        st->was_on = false;
        return;
    }
    if (had) {
        if (!sv_start_updater(g)) {
            // Remember that the updater still needs restoring and retry.
            write_stopped_marker(g);
            st->cleanup_pending = true;
            st->was_on = false;
            return;
        }
        unlink(g->stopped);
        log_line("OTA block off applied");
    }
    st->was_on = false;
    st->cleanup_pending = false;
    st->last_sig4[0] = 0;
    st->last_sig6[0] = 0;
}

static void write_pidfile(const Guard *g) {
    int fd = open(g->pidfile, O_WRONLY | O_CREAT | O_TRUNC | O_CLOEXEC, 0644);
    if (fd < 0) return;
    char buf[32];
    int n = snprintf(buf, sizeof buf, "%ld\n", (long)getpid());
    if (n > 0) {
        ssize_t w = write(fd, buf, (size_t)n);
        (void)w;
    }
    close(fd);
}

static void sleep_ms(long long ms) {
    struct timespec req = {(time_t)(ms / 1000), (long)(ms % 1000) * 1000000L};
    while (running && nanosleep(&req, &req) < 0 && errno == EINTR) {}
}

int main(int argc, char **argv) {
    bool once = argc == 2 && !strcmp(argv[1], "--once");
    if (argc > 1 && !once) {
        fputs("usage: allplay-ota-guard [--once]\n", stderr);
        return 2;
    }
    signal(SIGPIPE, SIG_IGN);
    signal(SIGHUP, SIG_IGN);
    struct sigaction sa;
    memset(&sa, 0, sizeof sa);
    sa.sa_handler = on_signal;
    sigemptyset(&sa.sa_mask);
    sigaction(SIGTERM, &sa, NULL);
    sigaction(SIGINT, &sa, NULL);

    Guard g;
    load_config(&g);
    if (g.uid == (uid_t)-1) {
        // Keep working without per-user firewall rules; updater service and
        // spool state still enforce the switch. log after opening the log.
    }

    int lock = open(g.lock, O_RDWR | O_CREAT | O_CLOEXEC, 0600);
    if (lock < 0) {
        fprintf(stderr, "allplay-ota-guard: open lock %s: %s\n", g.lock, strerror(errno));
        return 1;
    }
    if (flock(lock, LOCK_EX | LOCK_NB) != 0) {
        if (errno == EWOULDBLOCK || errno == EAGAIN) {
            close(lock);
            return 0;
        }
        fprintf(stderr, "allplay-ota-guard: lock %s: %s\n", g.lock, strerror(errno));
        close(lock);
        return 1;
    }
    write_pidfile(&g);
    open_log(&g);
    if (g.uid == (uid_t)-1)
        log_line("updater uid unavailable; firewall rules disabled, service block still active");
    log_line("started pid=%ld prefs=%s", (long)getpid(), g.prefs);

    GuardState st;
    memset(&st, 0, sizeof st);
    st.cleanup_pending = true;

    if (once) {
        reconcile(&g, &st, true);
        unlink(g.pidfile);
        log_line("once done");
        if (log_stream && log_stream != stderr) fclose(log_stream);
        close(lock);
        return 0;
    }

    while (running) {
        reconcile(&g, &st, false);
        if (!running) break;
        sleep_ms(LOOP_INTERVAL_MS);
    }
    log_line("stopped");
    unlink(g.pidfile);
    if (log_stream && log_stream != stderr) fclose(log_stream);
    close(lock);
    return 0;
}