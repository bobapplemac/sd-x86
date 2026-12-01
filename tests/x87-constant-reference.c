#include <inttypes.h>
#include <stdio.h>
#include <string.h>

#define MEASURE(instruction) do { \
    unsigned char raw[10]; \
    uint64_t sig; \
    uint16_t exp; \
    __asm__ volatile(instruction "\n\tfstpt %0" : "=m"(raw) :: "st"); \
    memcpy(&sig, raw, 8); \
    memcpy(&exp, raw + 8, 2); \
    printf("%u %-8s %04" PRIx16 " %016" PRIx64 "\n", rc, instruction, exp, sig); \
} while (0)

int main(void)
{
    uint16_t previous;
    __asm__ volatile("fnstcw %0" : "=m"(previous));
    for (unsigned rc = 0; rc < 4; rc++) {
        uint16_t control = 0x037f | (rc << 10);
        __asm__ volatile("fldcw %0" : : "m"(control));
        MEASURE("fldl2t");
        MEASURE("fldl2e");
        MEASURE("fldpi");
        MEASURE("fldlg2");
        MEASURE("fldln2");
    }
    __asm__ volatile("fldcw %0" : : "m"(previous));
    return 0;
}
