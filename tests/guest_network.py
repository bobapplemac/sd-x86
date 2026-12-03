"""Read the expected guest station address from a host machine MAC file."""

import re


def expected_guest_mac(path):
    address = path.read_text(encoding="ascii").strip().lower()
    if not re.fullmatch(r"[0-9a-f][26ae][0-9a-f]{10}", address):
        raise ValueError(f"Expected a generated locally administered unicast MAC in {path}")
    return ":".join(address[index:index + 2] for index in range(0, 12, 2))
