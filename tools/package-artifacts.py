"""Package the finished, locally verified SD-x86 build products."""

import gzip
from pathlib import Path
from shutil import copyfileobj
import tarfile
import tempfile
import zipfile

from artifact_files import DOTNET_NOTICES, GUEST_FILES, HOST_EXECUTABLES, sha256, write_checksums


ROOT = Path(__file__).resolve().parents[1]
ARTIFACTS = ROOT / "artifacts"
HOST_SCRIPTS = {
    "win-x64": ("sd-x86.ps1", "tools/network-windows.ps1"),
    "linux-x64": ("sd-x86.sh", "tools/network-linux.sh"),
}


def package_files(target, expected):
    directory = ARTIFACTS / target
    files = (*expected, "provenance.txt")
    manifest = directory / "SHA256SUMS"
    if not manifest.is_file():
        raise RuntimeError(f"Build the {target} artifacts before packaging")
    contents = "".join(f"{sha256(directory / name)}  {name}\n" for name in files)
    if manifest.read_text(encoding="ascii") != contents:
        raise RuntimeError(f"Checksums do not match the {target} artifacts. Rebuild before packaging.")
    paths = {name: directory / name for name in (*files, "SHA256SUMS")}
    paths["SD-x86-LICENSE.txt"] = ROOT / "LICENSE"
    paths["Build.md"] = ROOT / "docs/Build.md"
    paths["Distribution.md"] = ROOT / "docs/Distribution.md"
    if target in HOST_SCRIPTS:
        paths["QuickStart.md"] = ROOT / "docs/QuickStart.md"
        paths["MachineConfiguration.md"] = ROOT / "docs/MachineConfiguration.md"
        paths["machine.example.conf"] = ROOT / "docs/machine.example.conf"
        paths["Networking.md"] = ROOT / "docs/Networking.md"
        paths["GuestRecipes.md"] = ROOT / "docs/GuestRecipes.md"
        paths.update({name: ROOT / name for name in HOST_SCRIPTS[target]})
    if target in GUEST_FILES and target != "bios":
        paths["GuestRecipes.md"] = ROOT / "docs/GuestRecipes.md"
    return paths


def write_zip(destination, paths):
    with zipfile.ZipFile(destination, "w") as archive:
        for name, path in paths.items():
            entry = zipfile.ZipInfo(name)
            entry.compress_type = zipfile.ZIP_DEFLATED
            with path.open("rb") as source, archive.open(entry, "w") as output:
                copyfileobj(source, output)


def write_tar(destination, paths):
    with destination.open("wb") as raw, gzip.GzipFile(filename="", mode="wb", fileobj=raw, mtime=0) as compressed:
        with tarfile.open(fileobj=compressed, mode="w|") as archive:
            for name, path in paths.items():
                entry = tarfile.TarInfo(name)
                entry.size = path.stat().st_size
                entry.mode = 0o755 if name == "sd-x86" or name.endswith(".sh") else 0o644
                with path.open("rb") as source:
                    archive.addfile(entry, source)


def main():
    inputs = {target: (name, *DOTNET_NOTICES) for target, name in HOST_EXECUTABLES.items()}
    inputs.update(GUEST_FILES)
    products = {target: package_files(target, files) for target, files in inputs.items()}
    build = ROOT / ".build"
    build.mkdir(exist_ok=True)
    with tempfile.TemporaryDirectory(dir=build, prefix="package-") as temporary:
        stage = Path(temporary)
        archives = []
        for target, paths in products.items():
            if target == "win-x64":
                name = f"sd-x86-{target}.zip"
                write_zip(stage / name, paths)
            else:
                name = f"sd-x86-{target}.tar.gz"
                write_tar(stage / name, paths)
            archives.append(name)
        write_checksums(stage, archives)
        destination = ARTIFACTS / "release"
        destination.mkdir(exist_ok=True)
        for name in (*archives, "SHA256SUMS"):
            (stage / name).replace(destination / name)
    print(f"Packaged {destination.relative_to(ROOT)}", flush=True)


if __name__ == "__main__":
    main()
