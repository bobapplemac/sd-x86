#!/usr/bin/env bash
# Compile the independent reference outside the production process.
set -euo pipefail
if [[ $# != 2 ]]; then
    echo "Usage: $0 OUTPUT_DIRECTORY PATH_TO_SDx86.Checks.dll" >&2
    exit 2
fi

root=$(cd "$(dirname "$0")/.." && pwd)
checks=$(realpath "$2")
dotnet=${SDX86_DOTNET:-dotnet}
mkdir -p "$1"
cd "$1"
output=$PWD
archive=SoftFloat-3e.zip
if [[ ! -f $archive ]]; then
    curl -fLsS --retry 1 --remove-on-error -O https://www.jhauser.us/arithmetic/SoftFloat-3e.zip
fi
echo '21130ce885d35c1fe73fc1e1bf2244178167e05c6747cad5f450cc991714c746  SoftFloat-3e.zip' | sha256sum --check
mkdir reference
python3 -m zipfile -e "$archive" reference
source=$output/reference/SoftFloat-3e
build=$source/build/Linux-x86_64-GCC
make -s -C "$build" -j"${JOBS:-4}" SPECIALIZE_TYPE=8086
gcc -std=c11 -Werror -DSOFTFLOAT_FAST_INT64 -I"$build" -I"$source/source/include" \
    "$root/tests/softfloat-oracle.c" "$build/softfloat.a" -o "$output/softfloat-oracle"
python3 "$root/tests/generate-x87-inputs.py" | "$output/softfloat-oracle" > "$output/x87-vectors.txt"
sha256sum "$output/x87-vectors.txt"
"$dotnet" "$checks" --x87-softfloat "$output/x87-vectors.txt"
