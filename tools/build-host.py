"""Build, check, and publish the SD-x86 managed applications."""

import argparse
import json
from pathlib import Path
import platform
import re
from shutil import copyfile
import subprocess
import tempfile

from artifact_files import DOTNET_NOTICES, HOST_EXECUTABLES, write_checksums


ROOT = Path(__file__).resolve().parents[1]
BUILD = ROOT / ".build"
MANAGED = BUILD / "host" / f"{platform.system().lower()}-{platform.machine().lower()}"
ARTIFACTS = ROOT / "artifacts"
HOST_PROJECT = "src/SDx86.Host/SDx86.Host.csproj"


def run_dotnet(dotnet, *args):
    try:
        subprocess.run([dotnet, *args], cwd=ROOT, check=True)
    except FileNotFoundError:
        raise SystemExit(
            f"Cannot find the .NET executable {dotnet!r}. Install a stable .NET 10 SDK. "
            "Put dotnet on PATH or pass DOTNET=/path/to/dotnet to make. See docs/Build.md."
        ) from None
    except subprocess.CalledProcessError as error:
        raise SystemExit(error.returncode) from None


def native_rid():
    if platform.machine().lower() in {"amd64", "x86_64"}:
        if platform.system() == "Windows":
            return "win-x64"
        if platform.system() == "Linux":
            return "linux-x64"
    raise RuntimeError("Native publication supports Windows x64 and glibc-based Linux x64")


def include_runtime_notices(stage, rid, managed):
    runtime_config = managed / "bin" / "SDx86.Host" / f"release_{rid}" / "sd-x86.runtimeconfig.json"
    frameworks = json.loads(runtime_config.read_text(encoding="utf-8"))["runtimeOptions"]["includedFrameworks"]
    version = next(framework["version"] for framework in frameworks if framework["name"] == "Microsoft.NETCore.App")
    assets = json.loads((managed / "obj/SDx86.Host/project.assets.json").read_text(encoding="utf-8"))
    pack = Path(f"microsoft.netcore.app.runtime.{rid}") / version
    for folder in assets["packageFolders"]:
        runtime = Path(folder) / pack
        if (runtime / "LICENSE.TXT").is_file() and (runtime / "THIRD-PARTY-NOTICES.TXT").is_file():
            copyfile(runtime / "LICENSE.TXT", stage / DOTNET_NOTICES[0])
            copyfile(runtime / "THIRD-PARTY-NOTICES.TXT", stage / DOTNET_NOTICES[1])
            break
    else:
        raise RuntimeError(f"Missing license or notices for the published .NET runtime {pack}")
    (stage / "provenance.txt").write_text(f"Release profile {rid}\nMicrosoft.NETCore.App {version}\n",
                                          encoding="ascii")


def publish(dotnet, rid):
    name = HOST_EXECUTABLES[rid]
    BUILD.mkdir(exist_ok=True)
    with tempfile.TemporaryDirectory(dir=BUILD, prefix=f"publish-{rid}-") as output:
        stage = Path(output)
        managed = MANAGED / rid
        publish_executable(dotnet, rid, stage)
        include_runtime_notices(stage, rid, managed)
        files = (name, *DOTNET_NOTICES, "provenance.txt")
        write_checksums(stage, files)
        destination = ARTIFACTS / rid
        destination.mkdir(parents=True, exist_ok=True)
        for filename in (*files, "SHA256SUMS"):
            (stage / filename).replace(destination / filename)
    print(f"Published {(destination / name).relative_to(ROOT)}", flush=True)


def publish_executable(dotnet, rid, stage):
    run_dotnet(dotnet, "publish", HOST_PROJECT, "-c", "Release",
               f"-p:PublishProfile={rid}", "--artifacts-path", MANAGED / rid,
               "--output", stage)
    name = HOST_EXECUTABLES[rid]
    if {entry.name for entry in stage.iterdir()} != {name} or not (stage / name).is_file():
        raise RuntimeError(f"Expected only the single-file executable {name} in {stage}")
    return stage / name


def config_reference(command, *, update=False):
    if Path(command[0]).is_file():
        command = [Path(command[0]).resolve(), *command[1:]]
    destination = ROOT / "docs/machine.example.conf"
    with tempfile.TemporaryDirectory(prefix="sdx86-config-reference-") as scratch:
        reference = subprocess.check_output([*command, "--config-help"], cwd=scratch, text=True, timeout=30)
        if not update and (not destination.is_file() or reference.encode("utf-8") != destination.read_bytes()):
            raise RuntimeError("Configuration reference is stale. Run make config-reference and review the diff.")

        sections = dict(re.findall(r"(?m)^\[([a-z]+)\]\n((?:[a-z.-]+=.*\n)+)", reference))
        alternatives = re.findall(r"(?m)^# \[([a-z]+)\]\n((?:# [a-z.-]+=.*\n)+)", reference)
        examples = [(reference, ("BIOS ROM:", "Disk:", "NE2000: absent"))]
        expected = {
            "method=linux": ("Linux kernel:", "Initramfs:"),
            "connected=false": ("NE2000: disconnected",),
            "backend=tap-windows": ("NE2000: tap-windows:",),
            "backend=tap": ("NE2000: tap:sxlab1",),
        }
        for section, example in alternatives:
            body = "\n".join(line.removeprefix("# ") for line in example.splitlines()) + "\n"
            key = next((line for line in body.splitlines() if line in expected), None)
            if key is None or section not in sections:
                raise RuntimeError(f"Unrecognized configuration example in [{section}]")
            values = sections | {section: body}
            config = "\n".join(f"[{name}]\n{body}" for name, body in values.items())
            examples.append((config, expected.pop(key)))
        if expected:
            raise RuntimeError(f"Configuration examples are missing: {', '.join(expected)}")

        path = Path(scratch) / "machine.conf"
        for config, markers in examples:
            path.write_text(config, encoding="utf-8")
            result = subprocess.check_output([*command, "--inspect-config", path], cwd=scratch, text=True, timeout=30)
            if any(marker not in result for marker in markers):
                raise RuntimeError(f"Configuration example did not match {markers}:\n{result}")
    if update:
        destination.write_bytes(reference.encode("utf-8"))
    print("Verified machine configuration reference and all five examples", flush=True)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--dotnet", default="dotnet")
    parser.add_argument("command", choices=("build", "test", "publish", "clean", "config-reference"))
    parser.add_argument("--rid", choices=HOST_EXECUTABLES)
    args = parser.parse_args()
    if args.command in ("build", "clean"):
        run_dotnet(args.dotnet, args.command, "SDx86.slnx", "-c", "Release",
                   "--artifacts-path", MANAGED)
        if args.command == "clean":
            for rid in HOST_EXECUTABLES:
                if (MANAGED / rid).is_dir():
                    run_dotnet(args.dotnet, "clean", HOST_PROJECT, "-c", "Release", "-r", rid,
                               "--artifacts-path", MANAGED / rid)
    elif args.command == "test":
        run_dotnet(args.dotnet, MANAGED / "bin/SDx86.Checks/release/SDx86.Checks.dll")
        config_reference([args.dotnet, MANAGED / "bin/SDx86.Host/release/sd-x86.dll"])
    elif args.command == "config-reference":
        BUILD.mkdir(exist_ok=True)
        with tempfile.TemporaryDirectory(dir=BUILD, prefix="config-reference-") as output:
            executable = publish_executable(args.dotnet, native_rid(), Path(output))
            config_reference([executable], update=True)
    else:
        publish(args.dotnet, args.rid or native_rid())


if __name__ == "__main__":
    main()
