"""Append an original guest validation executable to the verified Stage 1 initrd."""
import argparse
import gzip
import hashlib
import pathlib
import shutil
import subprocess
import tempfile


def newc_entry(name, content, mode, inode):
    # Linux's newc format uses 13 fixed-width hexadecimal fields after its magic.
    encoded_name = name.encode("ascii") + b"\0"
    fields = (inode, mode, 0, 0, 1, 0, len(content), 0, 0, 0, 0, len(encoded_name), 0)
    record = b"070701" + "".join(f"{value:08x}" for value in fields).encode("ascii")
    record += encoded_name
    record += bytes((-len(record)) % 4)
    return record + content + bytes((-len(content)) % 4)


def build(options):
    repository = pathlib.Path(__file__).resolve().parents[1]
    fixtures = repository / "tests" / "fixtures"
    programs = [("stage1-userspace.asm", "sdx86-user-checks")]
    if options.with_sleep:
        programs.append(("stage1-sleep.asm", "sdx86-sleep"))
    payload = bytearray()
    with tempfile.TemporaryDirectory() as directory:
        object_file = pathlib.Path(directory) / "guest.o"
        guest = pathlib.Path(directory) / "guest"
        for inode, (source, name) in enumerate(programs, start=1):
            subprocess.run([options.nasm, "-f", "elf32", str(fixtures / source), "-o", str(object_file)], check=True)
            subprocess.run([options.ld, "-m", "elf_i386", "-static", "--build-id=none", "--strip-all",
                            str(object_file), "-o", str(guest)], check=True)
            payload += newc_entry(f"bin/{name}", guest.read_bytes(), 0o100755, inode)
    payload += newc_entry("TRAILER!!!", b"", 0, inode=len(programs) + 1)
    with options.base.open("rb") as base, options.output.open("xb") as output:
        shutil.copyfileobj(base, output)
        output.write(gzip.compress(payload, mtime=0))
    with options.output.open("rb") as output:
        digest = hashlib.file_digest(output, "sha256").hexdigest()
    print(f"{digest}  {options.output}")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("base", type=pathlib.Path, help="Rootfs archive produced by build-stage1-fixtures.sh")
    parser.add_argument("output", type=pathlib.Path)
    parser.add_argument("--nasm", default="nasm")
    parser.add_argument("--ld", default="ld")
    parser.add_argument("--with-sleep", action="store_true", help="Include the optional Linux nanosleep timing probe")
    build(parser.parse_args())


if __name__ == "__main__":
    main()
