"""Run the pinned Docker builders and install their finished artifacts."""

import argparse
import os
from pathlib import Path
import subprocess
import tempfile

from artifact_files import GUEST_FILES, write_checksums


ROOT = Path(__file__).resolve().parents[1]
BUILD = ROOT / ".build"
IMAGE = "sdx86-build:bookworm-20261123"


def bind(path, destination, readonly=False):
    option = f"type=bind,source={path},target={destination}"
    return ["--mount", option + (",readonly" if readonly else "")]


def run_container(docker, task, output, cache):
    command = [docker, "run", "--rm", "--platform", "linux/amd64", "--pull", "never",
               "--security-opt", "no-new-privileges"]
    fetch_network = os.environ.get("SDX86_DOCKER_FETCH_NETWORK")
    debian_image = task in ("debian-stock", "debian", "debian-fast")
    if task == "bios" or debian_image:
        command += ["--network", "none"]
    elif fetch_network:
        command += ["--network", fetch_network]
    if debian_image:
        # The isolated chroot uses a private /proc mount while assembling Debian.
        command += ["--cap-add", "SYS_ADMIN"]
        if os.environ.get("SDX86_DOCKER_MOUNT_PROFILE"):
            command += ["--security-opt", os.environ["SDX86_DOCKER_MOUNT_PROFILE"]]
    elif task in ("bios", "busybox", "debian-kernel", "debian-fast-kernel"):
        command += ["--cap-drop", "ALL"]
        if hasattr(os, "getuid"):
            command += ["--user", f"{os.getuid()}:{os.getgid()}"]
    command += ["--env", "JOBS", *bind(ROOT, "/src", readonly=True),
                *bind(cache, "/cache", readonly=debian_image), *bind(output, "/out"),
                IMAGE, "bash", "tools/containers/build-artifact.sh", task]
    subprocess.run(command, cwd=ROOT, check=True)


def install(docker, target, stage):
    files = (*GUEST_FILES[target], "provenance.txt")
    if any(not (stage / name).is_file() for name in files):
        raise RuntimeError(f"An expected {target} artifact is missing")
    image_id = subprocess.check_output([docker, "image", "inspect", "--format", "{{.Id}}", IMAGE],
                                       cwd=ROOT, text=True).strip()
    with (stage / "provenance.txt").open("a", encoding="utf-8") as stream:
        print(f"Docker toolchain image {image_id}", file=stream)
    write_checksums(stage, files)
    destination = ROOT / "artifacts" / target
    destination.mkdir(parents=True, exist_ok=True)
    for name in (*files, "SHA256SUMS"):
        (stage / name).replace(destination / name)
    print(f"Built {destination.relative_to(ROOT)}", flush=True)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--docker", default="docker")
    parser.add_argument("target", choices=("container", *GUEST_FILES))
    args = parser.parse_args()
    if args.target == "container":
        command = [args.docker, "build", "--platform", "linux/amd64", "--tag", IMAGE]
        if network := os.environ.get("SDX86_DOCKER_FETCH_NETWORK"):
            command += ["--network", network]
        subprocess.run([*command, "tools/containers"], cwd=ROOT, check=True)
        return
    cache = BUILD / "cache" / args.target
    cache.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(dir=BUILD, prefix=f"{args.target}-") as output:
        stage = Path(output)
        if args.target == "debian-fast":
            run_container(args.docker, "debian-fast-inputs", stage, cache)
        elif args.target in ("debian-stock", "debian"):
            run_container(args.docker, "debian-inputs", stage, cache)
        if args.target in ("debian", "debian-fast"):
            run_container(args.docker, args.target + "-kernel", stage, cache)
        run_container(args.docker, args.target, stage, cache)
        install(args.docker, args.target, stage)


if __name__ == "__main__":
    main()
