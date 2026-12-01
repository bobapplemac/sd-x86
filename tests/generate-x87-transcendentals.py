"""Emit reproducible extended inputs for the MPFR x87 transcendental oracle."""
import random

INTEGER_BIT = 1 << 63
EXPONENT_BIAS = 16383


def normal(rng, low, high, signed=True):
    exponent = rng.randint(low, high) + EXPONENT_BIAS
    significand = rng.getrandbits(63) | INTEGER_BIT
    if signed:
        exponent |= rng.getrandbits(1) << 15
    return exponent, significand


def inputs(rng, operation, index):
    if operation < 4:
        if index < 8:
            # Neighbors of pi/2 and pi probe the documented reduction period.
            exponent = 0 if index < 4 else 1
            significand = 0xC90FDAA22168C234 + index % 4 - 1
        else:
            exponent = rng.randint(-160, 62)
            significand = rng.getrandbits(63) | INTEGER_BIT
        return ((exponent + EXPONENT_BIAS) | (rng.getrandbits(1) << 15), significand), (0, 0)
    if operation == 4:
        if index < 2:
            return (EXPONENT_BIAS | (index << 15), INTEGER_BIT), (0, 0)
        return normal(rng, -160, -1), (0, 0)
    if operation == 5:
        if index < 8:
            signed_zero = (index & 1) << 15, 0
            signed_one = EXPONENT_BIAS | ((index & 2) << 14), INTEGER_BIT
            return (signed_zero, signed_one) if index < 4 else (signed_one, signed_zero)
        return normal(rng, -1600, 1600), normal(rng, -1600, 1600)
    factor = (EXPONENT_BIAS, INTEGER_BIT) if index < 16 else normal(rng, -420, 420)
    if operation == 6:
        if index < 8:
            return (EXPONENT_BIAS, INTEGER_BIT + index), factor
        if index < 16:
            return (EXPONENT_BIAS - 1, (2 * INTEGER_BIT) - (index - 7)), factor
        return normal(rng, -520, 520, signed=False), factor
    return normal(rng, -230, -3), factor


def main():
    rng = random.Random(0x686A87)
    for operation in range(8):
        for rounding in range(4):
            for index in range(80):
                (left_exponent, left_significand), (right_exponent, right_significand) = inputs(rng, operation, index)
                print(f"{operation} {rounding} {left_exponent:04x} {left_significand:016x} "
                      f"{right_exponent:04x} {right_significand:016x}")


if __name__ == "__main__":
    main()
