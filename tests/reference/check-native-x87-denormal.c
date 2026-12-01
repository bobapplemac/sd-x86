#include <stdint.h>
#include <stdio.h>
#include <string.h>

int main(void)
{
    const unsigned char minimum_denormal[10] = { 1 };
    unsigned char result[10];
    uint16_t status;
    __asm__ volatile (
        "fninit\n"
        "fldt %[input]\n"
        "fldz\n"
        "faddp %%st(0), %%st(1)\n"
        "fnstsw %%ax\n"
        "fstpt %[result]"
        : "=&a"(status), [result] "=m"(result)
        : [input] "m"(minimum_denormal)
        : "st", "st(1)");
    if ((status & 0x3f) != 2 || memcmp(result, minimum_denormal, sizeof result) != 0) {
        fprintf(stderr, "Expected a denormal operand exception and exact result, got status=%04x\n", status);
        return 1;
    }
    puts("PASS host x87 reports a denormal operand and returns the exact denormal result");
    return 0;
}
