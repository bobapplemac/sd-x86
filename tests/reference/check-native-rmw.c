#define _GNU_SOURCE
#include <signal.h>
#include <stdint.h>
#include <stdio.h>
#include <sys/mman.h>
#include <ucontext.h>
#include <unistd.h>

static volatile sig_atomic_t reported_write_fault;
static void *fault_address;
extern char after_locked_increment[];

static void check_sigsegv(int signal, siginfo_t *info, void *state)
{
    ucontext_t *context = state;
    greg_t *registers = context->uc_mcontext.gregs;
    reported_write_fault = signal == SIGSEGV && info->si_addr == fault_address &&
        registers[REG_TRAPNO] == 14 && (registers[REG_ERR] & 2) != 0;
    registers[REG_RIP] = (greg_t)(uintptr_t)after_locked_increment;
}

int main(void)
{
    long page_size = sysconf(_SC_PAGESIZE);
    if (page_size <= 0)
        return 1;
    void *page = mmap(NULL, (size_t)page_size, PROT_NONE, MAP_PRIVATE | MAP_ANONYMOUS, -1, 0);
    if (page == MAP_FAILED) {
        perror("mmap");
        return 1;
    }

    struct sigaction action = { .sa_sigaction = check_sigsegv, .sa_flags = SA_SIGINFO };
    sigemptyset(&action.sa_mask);
    if (sigaction(SIGSEGV, &action, NULL) != 0) {
        perror("sigaction");
        return 1;
    }

    fault_address = page;
    __asm__ volatile (
        "lock incl (%0)\n"
        ".globl after_locked_increment\n"
        "after_locked_increment:"
        : : "r"(page) : "cc", "memory");

    if (!reported_write_fault) {
        fputs("Expected a write page fault for LOCK INC.\n", stderr);
        return 1;
    }
    puts("PASS host reported a write page fault for LOCK INC");
    return 0;
}
