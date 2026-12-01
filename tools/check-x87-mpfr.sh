#!/usr/bin/env bash
# Build an independent x64 Linux MPFR oracle. Install the MPFR/GMP development
# headers, or supply include paths via C_INCLUDE_PATH and the library via MPFR_LIBS.
set -euo pipefail
if [[ $# != 2 ]]; then
    echo "Usage: $0 OUTPUT_DIRECTORY PATH_TO_SDX86.Checks.dll" >&2
    exit 2
fi

root=$(cd "$(dirname "$0")/.." && pwd)
checks=$(realpath "$2")
dotnet=${SDX86_DOTNET:-dotnet}
mkdir -p "$1"
output=$(realpath "$1")
read -r -a mpfr_libraries <<< "${MPFR_LIBS:--lmpfr}"
gcc -std=c11 -O2 -Wall -Wextra -Werror "$root/tests/mpfr-x87-oracle.c" "${mpfr_libraries[@]}" -o "$output/mpfr-x87-oracle"
python3 "$root/tests/generate-x87-transcendentals.py" | "$output/mpfr-x87-oracle" > "$output/x87-transcendentals.txt"
sha256sum "$output/x87-transcendentals.txt"
"$dotnet" "$checks" --x87-transcendentals "$output/x87-transcendentals.txt"
