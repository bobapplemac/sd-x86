#define _GNU_SOURCE
#include <signal.h>
#include <stdint.h>
#include <stdio.h>
#include <string.h>
#include <sys/mman.h>
#include <sys/time.h>
#include <ucontext.h>

static const size_t length = 128 * 1024 * 1024;
static volatile sig_atomic_t interrupted_repeat;
extern char repeat_stos[];

static void check_alarm(int signal, siginfo_t *info, void *state)
{
    (void)info;
    const ucontext_t *context = state;
    const greg_t *registers = context->uc_mcontext.gregs;
    greg_t remaining = registers[REG_RCX];
    if (signal == SIGALRM && registers[REG_RIP] == (greg_t)(uintptr_t)repeat_stos &&
        remaining > 0 && (uint64_t)remaining < length)
        interrupted_repeat = 1;
}

int main(void)
{
    unsigned char *buffer = mmap(NULL, length, PROT_READ | PROT_WRITE,
                                MAP_PRIVATE | MAP_ANONYMOUS, -1, 0);
    if (buffer == MAP_FAILED) {
        perror("mmap");
        return 1;
    }
    memset(buffer, 0, length);
    struct sigaction action = { .sa_sigaction = check_alarm, .sa_flags = SA_SIGINFO };
    sigemptyset(&action.sa_mask);
    if (sigaction(SIGALRM, &action, NULL) != 0) {
        perror("sigaction");
        return 1;
    }

    const unsigned delays[] = { 100, 250, 500, 1000, 2000, 5000 };
    for (unsigned trial = 0; trial < sizeof delays / sizeof *delays && !interrupted_repeat; trial++) {
        struct itimerval timer = { .it_value.tv_usec = delays[trial] };
        if (setitimer(ITIMER_REAL, &timer, NULL) != 0) {
            perror("setitimer");
            return 1;
        }
        size_t remaining = length;
        unsigned char *destination = buffer;
        __asm__ volatile (".globl repeat_stos\nrepeat_stos:\nrep stosb"
                          : "+c"(remaining), "+D"(destination) : "a"(0x5a) : "memory");
        if (remaining != 0 || destination != buffer + length || buffer[0] != 0x5a || buffer[length - 1] != 0x5a) {
            fputs("Interrupted REP did not finish its stores.\n", stderr);
            return 1;
        }
    }
    if (!interrupted_repeat) {
        fputs("The host timer did not sample an incomplete REP STOSB during any trial.\n", stderr);
        return 1;
    }
    puts("PASS host timer observed the REP instruction address and a partially consumed count");
    return munmap(buffer, length) != 0;
}
