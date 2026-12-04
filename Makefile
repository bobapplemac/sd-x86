.DEFAULT_GOAL := help

ifeq ($(OS),Windows_NT)
PYTHON ?= python
else
PYTHON ?= python3
endif
DOTNET ?= dotnet
DOCKER ?= docker
HOST_BUILD = $(PYTHON) tools/build-host.py --dotnet "$(DOTNET)"
GUEST_BUILD = $(PYTHON) tools/build-guest.py --docker "$(DOCKER)"

.PHONY: help all build test publish publish-win publish-linux config-reference container bios busybox debian-stock debian debian-fast images package clean

help:
	@echo SD-x86 build targets
	@echo   all            Test, publish for this host, and build guest artifacts
	@echo   build          Build the Release solution
	@echo   test           Run the managed correctness checks
	@echo   publish        Publish the native x64 executable
	@echo   publish-win    Publish the Windows x64 executable
	@echo   publish-linux  Publish the Linux x64 executable
	@echo   config-reference  Regenerate docs/machine.example.conf from the native executable
	@echo   container      Build the pinned Docker toolchain
	@echo   bios            Assemble SDx86-BIOS with Docker
	@echo   busybox        Build the Linux and BusyBox guest image with Docker
	@echo   debian-stock   Build the stock Debian guest image with Docker
	@echo   debian         Build Debian with the tailored SD-x86 kernel
	@echo   debian-fast    Build the less-hardened Debian image for trusted labs
	@echo   images         Build all BIOS and guest artifacts
	@echo   package        Package the finished Windows, Linux and guest artifacts
	@echo   clean          Clean managed build products in .build

all: test publish images

build:
	$(HOST_BUILD) build

test: build
	$(HOST_BUILD) test

publish:
	$(HOST_BUILD) publish

publish-win:
	$(HOST_BUILD) publish --rid win-x64

publish-linux:
	$(HOST_BUILD) publish --rid linux-x64

config-reference:
	$(HOST_BUILD) config-reference

container:
	$(GUEST_BUILD) container

bios busybox debian-stock debian debian-fast: container
	$(GUEST_BUILD) $@

images: bios busybox debian-stock debian debian-fast

package:
	$(PYTHON) tools/package-artifacts.py

clean:
	$(HOST_BUILD) clean
