#include <stdint.h>
#include <stdio.h>
#include <string.h>

int main(void)
{
    unsigned char state[108];
    __asm__ volatile (
        "fninit\n"
        "fld1\n"
        "fldz\n"
        "ffree %%st\n"
        ".byte 0xd9, 0xd9\n"
        "fnsave %0"
        : "=m"(state) : : "st", "st(1)");

    uint16_t status, tags, exponent;
    uint64_t significand;
    memcpy(&status, state + 4, sizeof status);
    memcpy(&tags, state + 8, sizeof tags);
    memcpy(&significand, state + 28, sizeof significand);
    memcpy(&exponent, state + 36, sizeof exponent);
    if (status != 0x3800 || tags != 0x3fff ||
        significand != UINT64_C(0x8000000000000000) || exponent != 0x3fff) {
        fprintf(stderr, "Unexpected D9 D9 state: status=%04x tags=%04x ST(0) exponent=%04x\n",
                status, tags, exponent);
        return 1;
    }
    puts("PASS D9 D9 retains live ST(1) and pops empty ST(0) without signaling underflow");
    return 0;
}
