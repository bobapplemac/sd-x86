"""Emit a deterministic finite-normal matrix for the independent SoftFloat arithmetic oracle."""
import random

SEED = 0x6863E


def main():
    rng = random.Random(SEED)
    for operation in range(5):
        for precision in (0, 2, 3):
            for rounding in range(4):
                control = 0x007F | (precision << 8) | (rounding << 10)
                for index in range(64):
                    left_exponent = rng.randint(-16382, 16383) if operation == 4 else rng.randint(-120, 120)
                    right_exponent = left_exponent if index % 8 == 0 else rng.randint(-120, 120)
                    left = 0x3FFF + left_exponent | ((rng.getrandbits(1) if operation != 4 else 0) << 15)
                    right = 0x3FFF + right_exponent | (rng.getrandbits(1) << 15)
                    significands = [rng.getrandbits(63) | (1 << 63) for _ in range(2)]
                    print(f"{operation} {control:04x} {left:04x} {significands[0]:016x} "
                          f"{right:04x} {significands[1]:016x}")


if __name__ == "__main__":
    main()
