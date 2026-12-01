"""Emit reproducible extended-normal inputs for the MPFR x87 periodic-function oracle."""
import random


def main():
    rng = random.Random(0x686A87)
    for operation in range(4):
        for rounding in range(4):
            for index in range(80):
                if index < 8:
                    # Neighbors of pi/2 and pi probe the documented reduction period.
                    exponent = 0 if index < 4 else 1
                    significand = 0xC90FDAA22168C234 + index % 4 - 1
                else:
                    exponent = rng.randint(-160, 62)
                    significand = rng.getrandbits(63) | (1 << 63)
                sign_exponent = (exponent + 16383) | (rng.getrandbits(1) << 15)
                print(f"{operation} {rounding} {sign_exponent:04x} {significand:016x}")


if __name__ == "__main__":
    main()
