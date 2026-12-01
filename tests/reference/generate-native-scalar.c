#include <stdint.h>
#include <stdio.h>

static uint32_t random_state = 0x68601027;

static uint32_t next_value(void)
{
    random_state ^= random_state << 13;
    random_state ^= random_state >> 17;
    random_state ^= random_state << 5;
    return random_state;
}

// Each instruction is executed directly on the reference CPU. BT supplies CF.
#define MEASURE(mnemonic) do {                                                  \
    if (bits == 16) {                                                            \
        __asm__ volatile ("btl $0, %[carry]\n" mnemonic "w %w[right], %w[result]\n" \
                          "pushfq\n popq %[flags]"                               \
                          : [result] "+&r"(result), [flags] "=&r"(flags)         \
                          : [right] "r"(right), [carry] "r"(carry) : "cc");      \
    } else {                                                                     \
        __asm__ volatile ("btl $0, %[carry]\n" mnemonic "l %[right], %[result]\n" \
                          "pushfq\n popq %[flags]"                               \
                          : [result] "+&r"(result), [flags] "=&r"(flags)         \
                          : [right] "r"(right), [carry] "r"(carry) : "cc");      \
    }                                                                            \
} while (0)

static void measure(unsigned operation, unsigned bits, unsigned carry, uint32_t left, uint32_t right)
{
    uint32_t result = left;
    uint64_t flags;
    switch (operation) {
        case 0: MEASURE("add"); break;
        case 1: MEASURE("or");  break;
        case 2: MEASURE("adc"); break;
        case 3: MEASURE("sbb"); break;
        case 4: MEASURE("and"); break;
        case 5: MEASURE("sub"); break;
        case 6: MEASURE("xor"); break;
        case 7: MEASURE("cmp"); break;
        default: return;
    }
    unsigned mask = (operation == 1 || operation == 4 || operation == 6) ? 0x8c5 : 0x8d5;
    printf("%u %u %u %08x %08x %08x %03x %03x\n",
           operation, bits, carry, left, right, result, (unsigned)flags & mask, mask);
}

int main(void)
{
    for (unsigned bits = 16; bits <= 32; bits += 16) {
        uint32_t sign = UINT32_C(1) << (bits - 1);
        uint32_t mask = sign | (sign - 1);
        const uint32_t edges[] = { 0, 1, 0xf, 0x10, 0x7f, 0x80, sign - 1, sign, mask - 1, mask };
        for (unsigned operation = 0; operation < 8; operation++) {
            for (unsigned carry = 0; carry < 2; carry++) {
                for (unsigned i = 0; i < sizeof edges / sizeof *edges; i++)
                    for (unsigned j = 0; j < sizeof edges / sizeof *edges; j++)
                        measure(operation, bits, carry, edges[i], edges[j]);
                for (unsigned i = 0; i < 128; i++) {
                    uint32_t left = next_value() & mask;
                    uint32_t right = next_value() & mask;
                    if (i % 4 == 0)
                        right = ((right & 0xff) ^ 0x80) - 0x80;
                    measure(operation, bits, carry, left, right & mask);
                }
            }
        }
    }
    return 0;
}
