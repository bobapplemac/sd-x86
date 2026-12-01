#define _GNU_SOURCE
#include <signal.h>
#include <stdint.h>
#include <stdio.h>
#include <ucontext.h>

static volatile sig_atomic_t debug_trap;
extern char after_int1[];

static void check_sigtrap(int signal, siginfo_t *info, void *state)
{
    (void)info;
    ucontext_t *context = state;
    const greg_t *registers = context->uc_mcontext.gregs;
    debug_trap = signal == SIGTRAP && registers[REG_TRAPNO] == 1 &&
        registers[REG_RIP] == (greg_t)(uintptr_t)after_int1;
}

int main(void)
{
    struct sigaction action = { .sa_sigaction = check_sigtrap, .sa_flags = SA_SIGINFO };
    sigemptyset(&action.sa_mask);
    if (sigaction(SIGTRAP, &action, NULL) != 0) {
        perror("sigaction");
        return 1;
    }
    __asm__ volatile (".byte 0xf1\n.globl after_int1\nafter_int1:" : : : "cc");
    if (!debug_trap) {
        fputs("INT1 must deliver #DB with the next instruction address.\n", stderr);
        return 1;
    }
    puts("PASS host INT1 vector and saved instruction address");

    unsigned accumulator = 0xabcd0402;
    unsigned char byte_zero, word_zero;
    __asm__ volatile (
        ".byte 0xf6, 0xc8, 0x02\n"           // TEST AL, 2, group 3 /1
        "setz %0\n"
        ".byte 0x66, 0xf7, 0xc8, 0, 0x08\n" // TEST AX, 800h, group 3 /1
        "setz %1\n"
        : "=&q"(byte_zero), "=&q"(word_zero), "+a"(accumulator) : : "cc");
    if (byte_zero != 0 || word_zero != 1 || accumulator != 0xabcd0402) {
        fputs("Group 3 /1 must test the requested width and leave the operand unchanged.\n", stderr);
        return 1;
    }
    puts("PASS host group 3 /1 TEST byte and word results");
    return 0;
}
