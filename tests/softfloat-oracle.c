#include <inttypes.h>
#include <stdio.h>
#include "platform.h"
#include "softfloat.h"

int main(void)
{
    unsigned operation, control;
    extFloat80_t left, right, result;
    const uint_fast8_t rounding_modes[] = {
        softfloat_round_near_even, softfloat_round_min, softfloat_round_max, softfloat_round_minMag
    };
    const uint_fast8_t precisions[] = {32, 80, 64, 80};
    softfloat_detectTininess = softfloat_tininess_afterRounding;

    int count;
    while ((count = scanf("%u %x %" SCNx16 " %" SCNx64 " %" SCNx16 " %" SCNx64,
            &operation, &control, &left.signExp, &left.signif, &right.signExp, &right.signif)) == 6) {
        extF80_roundingPrecision = precisions[(control >> 8) & 3u];
        softfloat_roundingMode = rounding_modes[(control >> 10) & 3u];
        softfloat_exceptionFlags = 0;
        switch (operation) {
        case 0: result = extF80_add(left, right); break;
        case 1: result = extF80_mul(left, right); break;
        case 2: result = extF80_sub(left, right); break;
        case 3: result = extF80_div(left, right); break;
        case 4: result = extF80_sqrt(left); break;
        default: return 2;
        }

        unsigned x87_flags = 0;
        if (softfloat_exceptionFlags & softfloat_flag_inexact) x87_flags |= 0x20;
        if (softfloat_exceptionFlags & softfloat_flag_underflow) x87_flags |= 0x10;
        if (softfloat_exceptionFlags & softfloat_flag_overflow) x87_flags |= 0x08;
        if (softfloat_exceptionFlags & softfloat_flag_infinite) x87_flags |= 0x04;
        if (softfloat_exceptionFlags & softfloat_flag_invalid) x87_flags |= 0x01;
        printf("%u %04x %04" PRIx16 " %016" PRIx64 " %04" PRIx16 " %016" PRIx64
                " %04" PRIx16 " %016" PRIx64 " %02x\n", operation, control,
                left.signExp, left.signif, right.signExp, right.signif,
                result.signExp, result.signif, x87_flags);
    }
    return count == EOF ? 0 : 2;
}
