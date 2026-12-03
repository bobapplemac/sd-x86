#define _DEFAULT_SOURCE
#include <assert.h>
#include <sys/mman.h>
#include <sys/wait.h>
#include <unistd.h>

int main(void)
{
    long page_size = sysconf(_SC_PAGESIZE);
    assert(page_size > 0);
    volatile int *page = mmap(NULL, (size_t)page_size, PROT_READ | PROT_WRITE,
                              MAP_PRIVATE | MAP_ANONYMOUS, -1, 0);
    assert(page != MAP_FAILED);
    *page = 1;

    pid_t child = fork();
    assert(child >= 0);
    if (child == 0) {
        assert(*page == 1);
        *page = 2;
        _exit(*page != 2);
    }

    int status;
    assert(waitpid(child, &status, 0) == child);
    assert(WIFEXITED(status) && WEXITSTATUS(status) == 0);
    assert(*page == 1);
    return 0;
}
