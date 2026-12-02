FROM debian:bookworm-slim@sha256:311f7a192fd9a92b165a86b32fa3aae9005b11849bfb1db2d4fd784559ee464f

# Use the base image's signed Debian archive to bootstrap HTTPS certificates.
RUN apt-get update && apt-get install -y --no-install-recommends ca-certificates=20230311+deb12u1 \
    && rm -rf /var/lib/apt/lists/* /etc/apt/sources.list.d/debian.sources

# The snapshot's signed indices pin compiler and build dependency versions.
ENV DEBIAN_SNAPSHOT=https://snapshot.debian.org/archive/debian/20261123T000000Z/
RUN printf 'deb [check-valid-until=no] %s bookworm main\n' "$DEBIAN_SNAPSHOT" > /etc/apt/sources.list \
    && printf '%s\n' 'deb [check-valid-until=no] https://snapshot.debian.org/archive/debian-security/20261202T000000Z/ bookworm-security main' >> /etc/apt/sources.list \
    && apt-get update \
    && apt-get install -y --no-install-recommends \
        bc bison build-essential bzip2 cpio curl debian-archive-keyring debootstrap e2fsprogs flex \
        gcc-i686-linux-gnu grub-common grub-pc-bin iproute2 kmod libelf-dev libc6-dev-i386-cross \
        libssl-dev nasm openssl python3 systemd wget xz-utils \
    && rm -rf /var/lib/apt/lists/*

WORKDIR /src
