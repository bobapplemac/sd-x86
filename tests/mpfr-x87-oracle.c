#include <float.h>
#include <inttypes.h>
#include <stdio.h>
#include <string.h>

#include <mpfr.h>

static void print_extended(mpfr_t value, mpfr_rnd_t rounding)
{
    long double encoded = mpfr_get_ld(value, rounding);
    uint64_t significand;
    uint16_t sign_exponent;
    const unsigned char *bytes = (const unsigned char *)&encoded;
    memcpy(&significand, bytes, 8);
    memcpy(&sign_exponent, bytes + 8, 2);
    printf(" %04" PRIx16 " %016" PRIx64, sign_exponent, significand);
}

static void load_extended(mpfr_t value, uint16_t sign_exponent, uint64_t significand)
{
    mpfr_set_ui(value, (unsigned long)significand, MPFR_RNDN);
    mpfr_mul_2si(value, value, (sign_exponent & 0x7fff) - 16383 - 63, MPFR_RNDN);
    if (sign_exponent & 0x8000)
        mpfr_neg(value, value, MPFR_RNDN);
}

int main(void)
{
    _Static_assert(LDBL_MANT_DIG == 64 && LDBL_MAX_EXP == 16384,
                   "Use a compiler with x87 long double output");
    _Static_assert(sizeof(unsigned long) == 8, "Use an x64 Linux compiler");
    mpfr_t argument, factor, reduction_pi, pi, scaled, primary, second;
    mpfr_inits2(384, argument, factor, reduction_pi, pi, scaled, primary, second, (mpfr_ptr)0);
    mpfr_set_str(reduction_pi, "c90fdaa22168c234c", 16, MPFR_RNDN);
    mpfr_div_2ui(reduction_pi, reduction_pi, 66, MPFR_RNDN);
    mpfr_const_pi(pi, MPFR_RNDN);
    const mpfr_rnd_t rounding_modes[] = {MPFR_RNDN, MPFR_RNDD, MPFR_RNDU, MPFR_RNDZ};

    unsigned operation, rounding;
    uint16_t sign_exponent, factor_exponent;
    uint64_t significand, factor_significand;
    int count;
    while ((count = scanf("%u %u %" SCNx16 " %" SCNx64 " %" SCNx16 " %" SCNx64,
                          &operation, &rounding, &sign_exponent, &significand,
                          &factor_exponent, &factor_significand)) == 6) {
        if (rounding >= 4)
            return 2;
        load_extended(argument, sign_exponent, significand);
        load_extended(factor, factor_exponent, factor_significand);

        if (operation < 4) {
            // Intel documents the effective argument as x * mathematical pi / internal Pi.
            mpfr_mul(scaled, argument, pi, MPFR_RNDN);
            mpfr_div(scaled, scaled, reduction_pi, MPFR_RNDN);
        }
        mpfr_set_zero(second, 1);
        switch (operation) {
        case 0:
            mpfr_sin(primary, scaled, MPFR_RNDN);
            break;
        case 1:
            mpfr_cos(primary, scaled, MPFR_RNDN);
            break;
        case 2:
            mpfr_sin_cos(primary, second, scaled, MPFR_RNDN);
            break;
        case 3:
            mpfr_tan(primary, scaled, MPFR_RNDN);
            mpfr_set_ui(second, 1, MPFR_RNDN);
            break;
        case 4:
            mpfr_exp2m1(primary, argument, MPFR_RNDN);
            break;
        case 5:
            mpfr_atan2(primary, factor, argument, MPFR_RNDN);
            break;
        case 6:
            mpfr_log2(primary, argument, MPFR_RNDN);
            mpfr_mul(primary, primary, factor, MPFR_RNDN);
            break;
        case 7:
            mpfr_log2p1(primary, argument, MPFR_RNDN);
            mpfr_mul(primary, primary, factor, MPFR_RNDN);
            break;
        default:
            return 2;
        }

        printf("%u %u %04" PRIx16 " %016" PRIx64 " %04" PRIx16 " %016" PRIx64,
               operation, rounding, sign_exponent, significand, factor_exponent, factor_significand);
        print_extended(primary, rounding_modes[rounding]);
        print_extended(second, rounding_modes[rounding]);
        putchar('\n');
    }

    mpfr_clears(argument, factor, reduction_pi, pi, scaled, primary, second, (mpfr_ptr)0);
    return count == EOF ? 0 : 2;
}
