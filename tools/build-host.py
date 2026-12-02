"""Build, check, and publish the SD-x86 managed applications."""

import argparse
import json
from pathlib import Path
import platform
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
    subprocess.run([dotnet, *args], cwd=ROOT, check=True)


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
        run_dotnet(dotnet, "publish", HOST_PROJECT, "-c", "Release",
                   f"-p:PublishProfile={rid}", "--artifacts-path", managed,
                   "--output", stage)
        if {entry.name for entry in stage.iterdir()} != {name} or not (stage / name).is_file():
            raise RuntimeError(f"Expected only the single-file executable {name} in {stage}")
        include_runtime_notices(stage, rid, managed)
        files = (name, *DOTNET_NOTICES, "provenance.txt")
        write_checksums(stage, files)
        destination = ARTIFACTS / rid
        destination.mkdir(parents=True, exist_ok=True)
        for filename in (*files, "SHA256SUMS"):
            (stage / filename).replace(destination / filename)
    print(f"Published {(destination / name).relative_to(ROOT)}", flush=True)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--dotnet", default="dotnet")
    parser.add_argument("command", choices=("build", "test", "publish", "clean"))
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
    else:
        publish(args.dotnet, args.rid or native_rid())


if __name__ == "__main__":
    main()
