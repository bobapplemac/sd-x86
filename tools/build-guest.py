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
    if task in ("bios", "debian-stock"):
        command += ["--network", "none"]
    elif fetch_network:
        command += ["--network", fetch_network]
    if task == "debian-stock":
        # debootstrap's chroot uses a private /proc mount during initramfs creation.
        command += ["--cap-add", "SYS_ADMIN"]
        if os.environ.get("SDX86_DOCKER_MOUNT_PROFILE"):
            command += ["--security-opt", os.environ["SDX86_DOCKER_MOUNT_PROFILE"]]
    elif task in ("bios", "busybox"):
        command += ["--cap-drop", "ALL"]
        if hasattr(os, "getuid"):
            command += ["--user", f"{os.getuid()}:{os.getgid()}"]
    if hasattr(os, "getuid"):
        command += ["--env", f"HOST_UID={os.getuid()}", "--env", f"HOST_GID={os.getgid()}"]
    command += ["--env", "JOBS", *bind(ROOT, "/src", readonly=True),
                *bind(cache, "/cache", readonly=task == "debian-stock"), *bind(output, "/out"),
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
    digests = write_checksums(stage, files)
    if target == "debian-stock":
        private = BUILD / "private"
        private.mkdir(mode=0o700, exist_ok=True)
        credentials = Path(tempfile.mkdtemp(dir=private, prefix="debian-stock-")) / "credentials"
        (stage / "credentials").replace(credentials)
        (credentials.parent / "disk.sha256").write_text(f"{digests['disk.img']}\n", encoding="ascii")
        print(f"Local console credentials are in {credentials.relative_to(ROOT)}", flush=True)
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
        if args.target == "debian-stock":
            run_container(args.docker, "debian-inputs", stage, cache)
        run_container(args.docker, args.target, stage, cache)
        install(args.docker, args.target, stage)


if __name__ == "__main__":
    main()
