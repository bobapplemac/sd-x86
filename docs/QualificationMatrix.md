# Stage 1 and 2 qualification matrix

The [specification](DevelopmentSpecification.md) governs acceptance. The [engineering log](EngineeringLog.md) records individual contracts, exact tool and fixture versions, test results and outstanding evidence. G0, G1 and G2 remain open.

## Stage 1

| Criterion | Status | Evidence or remaining demonstration |
|---|---|---|
| S1-01 | Demonstrated on Windows | The direct loader entered the unmodified Linux 6.1.175 bzImage in protected mode and executed through kernel extraction. See the reproducible bounded probe in the engineering log. |
| S1-02 | Demonstrated on Windows | The Linux kernel early COM1 log shows completed memory-zone setup, supervisor write protection, available RAM and SLUB initialization. |
| S1-03 | Partial | Directed PIT IRQ0 wakes the CPU with deterministic fast-forward. Linux advances guest time and runs the watchdog kernel thread. Investigate the watchdog skew and capture guest timer IRQ counts. |
| S1-04 | Demonstrated on Windows | The unmodified Linux kernel entered the BusyBox executable at CPL3. |
| S1-05 | Open on SD-X86 | The independent QEMU run reached the BusyBox shell. The production CLI passes a synthetic COM1 echo on Windows and Ubuntu WSL2. Demonstrate the interactive Linux shell. |
| S1-06 | Open | Show more than one guest process executing and terminating on SD-X86. |
| S1-07 | Open on SD-X86 | The independent QEMU run exercised a RAM filesystem. Repeat on SD-X86. |
| S1-08 | Partial | Directed integer and x87 slices pass. A finite arithmetic sweep matches SoftFloat on both hosts. Execute guest integer and x87 programs and verify results. |
| S1-09 | Partial | A QEMU-compared ROM crosses rings with supervisor-only descriptor and kernel stack pages. Demonstrate privilege separation and user/kernel transitions under Linux. |
| S1-10 | Partial | Reset, scalar instruction slices, descriptor reload, REP partial completion, and standalone PIC have directed evidence. Twenty CPU ROMs, a serial register ROM and the PIC register script have QEMU comparisons. Page-fault restart and debug-register access have reference evidence with the recorded oracle differences. Finish the remaining encoding, system-mode, x87, peripheral and deterministic scheduler matrix. |
| S1-11 | Partial | Two fresh Linux-host fixture builds agree. Windows x64 and Ubuntu 24.04 x64 under WSL2 build and execute the directed check suite. Full SD-X86 boot on each host remains open. |
| S1-12 | Partial | The fixture script builds verified upstream sources with configuration changes. Demonstrate the complete boot path and review source. |

## Stage 2

| Criterion | Status | Evidence or remaining demonstration |
|---|---|---|
| S2-01 | Partial | Architectural register slice and far jump from the high reset alias. Remaining reset, board reset wiring and independent state checks are open. |
| S2-02–S2-05 | Open | SD-BIOS, POST, E820, ATA services, and conventional GRUB boot. |
| S2-06–S2-08 | Open | Cold-boot stock or D07-qualified kernel, normal systemd and serial login. A pinned stock candidate's config was examined. |
| S2-09 | Open | ATA read/write, flush and persistence on cold boot using disposable disk copies. |
| S2-10 | Planning evidence | The pinned Debian i386 kernel includes the ISA NE2000 driver. Production NIC, standard-driver probe and qualification remain open. |
| S2-11–S2-14 | Open | Isolated bidirectional IP, ping and independent-peer SSH in both directions. |
| S2-15–S2-16 | Open | Debian package installation, guest native GCC compile and run. |
| S2-17–S2-18 | Open | Shutdown, subsequent cold boot, and full Stage 1 regression suite. |
| S2-19 | Open | Boot on both required hosts, with Linux TAP followed by the Windows Ethernet backend. |
