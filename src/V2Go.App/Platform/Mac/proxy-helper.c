// Changes the macOS web proxy for V2Go. macOS lets only root do that on many Macs, so the app installs this program once,
// with the user's password, as root:admin 4750 (Services/ProxyHelper.cs). It passes on the few networksetup commands listed here and nothing else.
#include <stdio.h>
#include <string.h>
#include <unistd.h>

// argc includes the program name; 0 = any number of domains
static const struct { const char *name; int argc; } allowed[] = {
    {"-setwebproxy", 5}, {"-setsecurewebproxy", 5}, {"-setwebproxystate", 4}, {"-setsecurewebproxystate", 4},
    {"-setautoproxystate", 4}, {"-setproxybypassdomains", 0},
};

int main(int argc, char **argv) {
    for (size_t i = 0; argc >= 4 && i < sizeof allowed / sizeof *allowed; i++) {
        if (strcmp(argv[1], allowed[i].name) || (allowed[i].argc && allowed[i].argc != argc)) continue;
        if (setgid(0) || setuid(0)) { perror("proxy-helper"); return 1; }
        char *env[] = {"PATH=/usr/bin:/bin:/usr/sbin:/sbin", "LANG=C", NULL};
        argv[0] = "/usr/sbin/networksetup";
        execve(argv[0], argv, env);
        perror("networksetup");
        return 1;
    }
    fputs("proxy-helper: not allowed\n", stderr);
    return 2;
}
