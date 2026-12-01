#define _GNU_SOURCE
#include <signal.h>
#include <stdalign.h>
#include <stdint.h>
#include <stdio.h>
#include <ucontext.h>

static volatile sig_atomic_t alignment_trap;
extern char after_unaligned_store[];

static void check_sigbus(int signal, siginfo_t *info, void *state)
{
    /* Clear live AC before the C handler accesses context supplied by the kernel. */
    __asm__ volatile ("pushfq; andq $-262145, (%%rsp); popfq" ::: "cc", "memory");
    ucontext_t *context = state;
    greg_t *registers = context->uc_mcontext.gregs;
    alignment_trap = signal == SIGBUS && info->si_code == BUS_ADRALN &&
        registers[REG_TRAPNO] == 17 && registers[REG_ERR] == 0 &&
        (registers[REG_EFL] & (1 << 18)) != 0;
    registers[REG_EFL] &= ~(1 << 18);
    registers[REG_RIP] = (greg_t)(uintptr_t)after_unaligned_store;
}

int main(void)
{
    struct sigaction action = { .sa_sigaction = check_sigbus, .sa_flags = SA_SIGINFO };
    sigemptyset(&action.sa_mask);
    if (sigaction(SIGBUS, &action, NULL) != 0) {
        perror("sigaction");
        return 1;
    }

    alignas(8) unsigned char buffer[8] = {0};
    __asm__ volatile (
        "pushfq; orq $262144, (%%rsp); popfq\n"
        "movl $0x12345678, (%0)\n"
        ".globl after_unaligned_store\n"
        "after_unaligned_store:\n"
        "pushfq; andq $-262145, (%%rsp); popfq"
        : : "r"(buffer + 1) : "cc", "memory");

    if (!alignment_trap || buffer[1] != 0 || buffer[2] != 0 || buffer[3] != 0 || buffer[4] != 0) {
        fputs("Expected #AC(0) before changing any destination byte.\n", stderr);
        return 1;
    }
    puts("PASS host delivered #AC(0) before completing an unaligned store");
    return 0;
}
