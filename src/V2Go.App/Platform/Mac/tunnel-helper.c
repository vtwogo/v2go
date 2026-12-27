// Gives V2Go a network interface that carries the traffic of the whole Mac. Only root may make one, so the app installs this program once,
// with the user's password, as root:admin 4750 (Services/Tunnel.cs).
//
// Usage: tunnel-helper PROGRAM ARGS...
// Makes the interface, its routes and DNS as root, then runs PROGRAM as the user who called, with the interface as an open file (XRAY_TUN_FD).
// It ends, and everything it set up goes with it, when PROGRAM ends or when stdin is closed, which also happens if the app is killed.
#include <SystemConfiguration/SystemConfiguration.h>
#include <errno.h>
#include <fcntl.h>
#include <net/if_utun.h>
#include <poll.h>
#include <signal.h>
#include <stdio.h>
#include <string.h>
#include <sys/ioctl.h>
#include <sys/kern_control.h>
#include <sys/socket.h>
#include <sys/sys_domain.h>
#include <sys/wait.h>
#include <unistd.h>

// From 198.18.0.0/15, which no real network uses. The same numbers are in V2Go.Core/Tunnel.cs.
#define LOCAL "198.18.53.1"
#define DNS "198.18.53.2"
#define LOCAL6 "fd76:3267:6f::1"

static int fail(const char *what) { fprintf(stderr, "tunnel-helper: %s: %s\n", what, strerror(errno)); return -1; }

static int open_utun(char *name, socklen_t size) {
    int fd = socket(PF_SYSTEM, SOCK_DGRAM, SYSPROTO_CONTROL);
    if (fd < 0) return fail("socket");
    struct ctl_info info = {0};
    strlcpy(info.ctl_name, UTUN_CONTROL_NAME, sizeof info.ctl_name);
    if (ioctl(fd, CTLIOCGINFO, &info)) return fail("utun");
    struct sockaddr_ctl address = {.sc_len = sizeof address, .sc_family = AF_SYSTEM, .ss_sysaddr = AF_SYS_CONTROL, .sc_id = info.ctl_id, .sc_unit = 0}; // the next free one
    if (connect(fd, (struct sockaddr *)&address, sizeof address)) return fail("utun");
    if (getsockopt(fd, SYSPROTO_CONTROL, UTUN_OPT_IFNAME, name, &size)) return fail("utun name");
    fcntl(fd, F_SETFD, FD_CLOEXEC);
    return fd;
}

// Runs a system tool as root with an empty environment.
static int run(const char *const argv[]) {
    pid_t pid = fork();
    if (pid < 0) return fail("fork");
    if (!pid) {
        char *env[] = {NULL};
        dup2(open("/dev/null", O_RDWR), STDOUT_FILENO);
        if (!setgid(0) && !setuid(0)) execve(argv[0], (char *const *)argv, env);
        _exit(127);
    }
    int status;
    while (waitpid(pid, &status, 0) < 0) if (errno != EINTR) return fail("waitpid");
    if (!status) return 0;
    fprintf(stderr, "tunnel-helper: %s failed\n", argv[0]);
    return -1;
}
#define RUN(...) run((const char *const[]){__VA_ARGS__, NULL})

static CFStringRef text(const char *s) { return CFStringCreateWithCString(NULL, s, kCFStringEncodingUTF8); }
static CFArrayRef list(const char *s) { const void *one = text(s); return CFArrayCreate(NULL, &one, 1, &kCFTypeArrayCallBacks); }

// Registers the interface as the Mac's main connection, the way other VPNs appear. The entries belong to this session: macOS removes them when it ends.
static SCDynamicStoreRef publish(const char *name) {
    const void *option = kSCDynamicStoreUseSessionKeys, *yes = kCFBooleanTrue;
    CFDictionaryRef options = CFDictionaryCreate(NULL, &option, &yes, 1, &kCFTypeDictionaryKeyCallBacks, &kCFTypeDictionaryValueCallBacks);
    SCDynamicStoreRef store = SCDynamicStoreCreateWithOptions(NULL, CFSTR("v2go"), options, NULL, NULL);
    if (!store) return NULL;
    int first = 1;
    CFNumberRef one = CFNumberCreate(NULL, kCFNumberIntType, &first);
    const void *keys4[] = {kSCPropNetIPv4Addresses, kSCPropNetIPv4Router, kSCPropInterfaceName, kSCPropNetOverridePrimary};
    const void *values4[] = {list(LOCAL), text(LOCAL), text(name), one};
    const void *keysDns[] = {kSCPropNetDNSServerAddresses, kSCPropInterfaceName}, *valuesDns[] = {list(DNS), text(name)};
    CFDictionaryRef ipv4 = CFDictionaryCreate(NULL, keys4, values4, 4, &kCFTypeDictionaryKeyCallBacks, &kCFTypeDictionaryValueCallBacks);
    CFDictionaryRef dns = CFDictionaryCreate(NULL, keysDns, valuesDns, 2, &kCFTypeDictionaryKeyCallBacks, &kCFTypeDictionaryValueCallBacks);
    if (!SCDynamicStoreSetValue(store, CFSTR("State:/Network/Service/app.v2go.tunnel/DNS"), dns) ||
        !SCDynamicStoreSetValue(store, CFSTR("State:/Network/Service/app.v2go.tunnel/IPv4"), ipv4)) return NULL;
    return store;
}

static volatile sig_atomic_t stop;
static void on_stop(int s) { (void)s; stop = 1; }
static void on_child(int s) { (void)s; } // only interrupts poll

int main(int argc, char **argv) {
    extern char **environ;
    if (argc < 2 || argv[1][0] != '/') { fputs("usage: tunnel-helper PROGRAM ARGS...\n", stderr); return 2; }
    if (geteuid()) { fputs("tunnel-helper: not installed\n", stderr); return 2; }
    char *none[] = {NULL}, **users_environment = environ;
    environ = none; // nothing below may depend on what the caller put there
    signal(SIGPIPE, SIG_IGN);
    signal(SIGTERM, on_stop); signal(SIGINT, on_stop); signal(SIGHUP, on_stop); signal(SIGCHLD, on_child);

    char name[IF_NAMESIZE] = "";
    int utun = open_utun(name, sizeof name);
    if (utun < 0) return 1;
    // The routes are more specific than the normal ones, which stay for the program's own connections. They vanish together with the interface.
    if (RUN("/sbin/ifconfig", name, "inet", LOCAL, DNS, "netmask", "255.255.255.252", "mtu", "1500", "up") ||
        RUN("/sbin/ifconfig", name, "inet6", LOCAL6, "prefixlen", "126") ||
        RUN("/sbin/route", "-n", "add", "-inet", "-net", "0.0.0.0/1", "-interface", name) ||
        RUN("/sbin/route", "-n", "add", "-inet", "-net", "128.0.0.0/1", "-interface", name) ||
        RUN("/sbin/route", "-n", "add", "-inet6", "-net", "::/1", "-interface", name) ||
        RUN("/sbin/route", "-n", "add", "-inet6", "-net", "8000::/1", "-interface", name)) return 1;
    SCDynamicStoreRef store = publish(name);
    if (!store) { fprintf(stderr, "tunnel-helper: DNS: %s\n", SCErrorString(SCError())); return 1; }

    pid_t child = fork();
    if (child < 0) { fail("fork"); return 1; }
    if (!child) {
        // For good: with euid 0 these also set the saved ids.
        gid_t gid = getgid();
        uid_t uid = getuid();
        if (setgid(gid) || setuid(uid) || (uid && !setuid(0))) { fail("setuid"); _exit(1); }
        int in = open("/dev/null", O_RDONLY), tun = fcntl(utun, F_DUPFD, 3);
        char number[12];
        snprintf(number, sizeof number, "%d", tun);
        if (tun < 0 || dup2(in, STDIN_FILENO) < 0) { fail("interface"); _exit(1); }
        environ = users_environment;
        setenv("XRAY_TUN_FD", number, 1);
        signal(SIGPIPE, SIG_DFL); signal(SIGTERM, SIG_DFL); signal(SIGINT, SIG_DFL); signal(SIGHUP, SIG_DFL); signal(SIGCHLD, SIG_DFL);
        execv(argv[1], argv + 1);
        fail(argv[1]);
        _exit(127);
    }

    int status = 0;
    while (!stop) {
        if (waitpid(child, &status, WNOHANG) == child) return WIFEXITED(status) && WEXITSTATUS(status) ? WEXITSTATUS(status) : 1;
        struct pollfd in = {.fd = STDIN_FILENO, .events = POLLIN};
        char skipped[64];
        if (poll(&in, 1, 1000) > 0 && read(STDIN_FILENO, skipped, sizeof skipped) <= 0) break;
    }
    kill(child, SIGTERM);
    for (int i = 0; i < 20; i++) { if (waitpid(child, &status, WNOHANG) == child) return 0; usleep(100000); }
    kill(child, SIGKILL);
    waitpid(child, &status, 0);
    return 0;
}
