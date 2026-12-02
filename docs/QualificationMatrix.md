# Stage 1 and 2 qualification matrix

The [specification](DevelopmentSpecification.md) governs acceptance. The [engineering log](EngineeringLog.md) records exact tool and fixture versions, test results and outstanding evidence. The [processor profile](ProcessorProfile.md) tracks instruction and system coverage. G0, G1 and G2 are provisionally accepted for the configurations below. Final owner source acceptance remains pending. The disk, BIOS and network interfaces are defined in the [Stage 2 platform contracts](Stage2Contracts.md).

## Historical initial qualification at `0e7f881491119327597437fbdb1398a6bccde809`

### Stage 1

| Criterion | Status | Evidence or remaining demonstration |
|---|---|---|
| S1-01 | Demonstrated on Windows and Ubuntu WSL2 | The production CLI booted the pinned Linux 6.1.175 bzImage through the documented 32-bit entry. |
| S1-02 | Demonstrated on Windows and Ubuntu WSL2 | Both boots initialized memory management and reached userspace. The Windows early log captures memory-zone setup, supervisor write protection and SLUB. |
| S1-03 | Demonstrated on Windows and Ubuntu WSL2 | Linux counted over 7,300 IRQ0 deliveries and scheduled the validation program's parent and child. A verbose boot selects one-shot PIT timing while Linux's PIT clocksource still assumes periodic mode. The watchdog warning is documented under timing diagnostics. |
| S1-04 | Demonstrated on Windows and Ubuntu WSL2 | The unmodified Linux kernel started BusyBox 1.36.1. |
| S1-05 | Demonstrated on Windows and Ubuntu WSL2 | The production CLI took commands through COM1 and returned their output to the host. |
| S1-06 | Demonstrated on Windows and Ubuntu WSL2 | The guest check forks, runs the child and waits for its exit. Multiple shell commands also ran to completion. |
| S1-07 | Demonstrated on Windows and Ubuntu WSL2 | The shell wrote and read /tmp/ticks in the initramfs. |
| S1-08 | Demonstrated on Windows and Ubuntu WSL2 | The guest validated integer results and the raw x87 1/3 result. Scoped x87 qualification is tracked in S1-10. |
| S1-09 | Demonstrated on Windows and Ubuntu WSL2 | The guest verified its ring-3 selector, copy-on-write isolation and the Linux signal from ring-3 HLT. |
| S1-10 | Provisionally qualified | Independent evidence covers decoder and scalar operations, protected/VM86 transitions, classic/PSE/PAE paging, exceptions and restart, x87 numeric and architectural state, PIC/PIT/RTC/UART device behavior and deterministic scheduling. G1 records the exact suite totals and residual uncertainties. |
| S1-11 | Demonstrated on Windows and Ubuntu WSL2 | Two fresh Linux-host fixture builds agreed. The pinned kernel reached an interactive shell on both hosts with the base and validation archives. |
| S1-12 | Demonstrated for the fixture boot path | Upstream Linux and BusyBox build from verified sources with configuration changes. The supplemental archive adds an original guest check program. Owner source review remains pending. |

### Stage 2

| Criterion | Status | Evidence or remaining demonstration |
|---|---|---|
| S2-01 | Demonstrated on Windows and Ubuntu WSL2 | CPU reset enters the high ROM alias and transfers to the SD-BIOS POST in real mode. Directed checks cover the reset state and board fast reset. |
| S2-02–S2-05 | Demonstrated on Windows and Ubuntu WSL2 | SD-BIOS POST and BIOS service checks pass. Packaged Debian GRUB cold-boots both the Stage 1 fixture and the installed Debian disk through SD-BIOS and ATA. |
| S2-06 | Demonstrated on Windows and Ubuntu WSL2 | The unmodified stock Debian 6.1.0-47-686-pae kernel starts through SD-BIOS, ATA and packaged GRUB. |
| S2-07–S2-08 | Demonstrated on Windows and Ubuntu WSL2 | The production cold boot mounted ext4 through the stock ATA driver, reached the normal multi-user systemd target and authenticated the real serial login on both hosts. |
| S2-09 | Demonstrated on Windows and Ubuntu WSL2 | Two raw sectors survived PIO write, flush, file reopen and a fresh ROM boot on both hosts. The installed Debian guest also wrote and synced an ext4 marker, shut down and read it back in a fresh VM using the same raw disk on each host. |
| S2-10 | Demonstrated on Ubuntu WSL2 | The stock Debian `ne` driver bound the emulated NE2000 at 300h and IRQ5. Directed groups and independent ROMs cover registers, remote DMA, receive ring, transmit and IRQ. |
| S2-11–S2-13 | Demonstrated on Ubuntu WSL2 | The private TAP subnet passed three pings in each direction. Independent Ubuntu OpenSSH authenticated and ran a command under the guest's normal OpenSSH server. |
| S2-14 | Demonstrated on Ubuntu WSL2 | The corrected NIC delivered the key-exchange segment that previously stalled. Debian OpenSSH authenticated to an independent Paramiko peer and verified the command result. |
| S2-15–S2-16 | Demonstrated on Windows and Ubuntu WSL2 | Installed and executed verified Debian `hello` 2.10-3 i386. Guest GCC compiled and ran a native C program. |
| S2-17 | Demonstrated on Windows and Ubuntu WSL2 | Both production guests completed normal systemd shutdown and subsequently cold-booted through SD-BIOS and official GRUB to an authenticated serial shell from the same image. |
| S2-18 | Demonstrated on Windows and Ubuntu WSL2 | All Stage 1 directed, independent reference and production direct-boot regressions passed after the Stage 2 implementation. |
| S2-19 | Provisionally qualified | Both hosts passed SD-BIOS and official GRUB boot, authenticated serial login, native GCC, offline package installation, shutdown and cold persistence. The full Debian network demonstration ran on Linux TAP. The Windows host uses independently qualified isolated loopback Ethernet. |

### Qualified host configurations

| Host | System | Ethernet |
|---|---|---|
| Windows x64 build 26200 | Production Stage 1 direct boot and Stage 2 Debian cold boot and persistence | Independent loopback frame exchange, including the post-wrap boundary. TAP-Windows6 argument and missing-adapter checks passed. Live TAP-Windows6 frame testing was skipped because no dedicated adapter was present and the session lacked administrator privileges to provision one. |
| Ubuntu 24.04 x64 under WSL2 6.18.54.1 | Production Stage 1 direct boot and Stage 2 Debian cold boot and persistence | Linux TAP with independent frame exchange, the stock `ne` driver, bidirectional IPv4 and ICMP, and authenticated SSH both ways. Independent loopback frame exchange also passed. |

Both hosts used .NET SDK 10.0.401 and runtime 10.0.12. The stock Debian kernel and its configuration were unchanged. The fixture composes the initramfs and configures GRUB and the serial console. [Debian fixture](DebianFixture.md).

## First post-qualification revision

| Revision check | Evidence |
|---|---|
| Deterministic Stage 1, Windows and Ubuntu WSL2 | Both passed the serial shell, timer, process, privilege and arithmetic checks. Both serial transcripts match the historical run byte for byte. |
| Real-time Stage 1, Windows and Ubuntu WSL2 | Both reached the serial shell and passed guest IRQ, process, privilege and arithmetic checks. The final two-second Linux sleep measured 2.016 host seconds on Windows and 2.030 on WSL2. Clocksource selection varied across boots. |
| Native Windows Ethernet and Stage 2 deterministic | The independent Windows ARP request and guest NE2000 reply passed. The CLI exited at the step limit and the same adapter opened again. Stock Debian bound `ne` at 300h and IRQ5 and passed three ICMP exchanges in each direction, two authenticated SSH directions, and systemd shutdown. |
| Deterministic Stage 2, Ubuntu WSL2 | The stock Debian guest booted via SD-BIOS and GRUB, compiled and ran a C program, synced the marker, exchanged ICMP and authenticated SSH both ways over isolated TAP, and halted normally. |
| Real-time Stage 2, Windows and Ubuntu WSL2 | The stock guest booted via SD-BIOS and GRUB into systemd. Both runs timed out waiting for `dev-ttyS0.device` and the serial getty failed before authentication and Debian networking. The independent QEMU machine reproduced the timeout at constrained instruction rates. |
| Real-time native Ethernet, Windows and Ubuntu WSL2 | Independent raw frame checks through Windows TAP-Windows6 and Linux TAP passed. Windows also passed normal backend shutdown and reuse of the same dedicated adapter. |
| Real-time board timing | Both hosts tracked externally measured elapsed time and UTC. The HLT ROM passed 20 IRQ0 deliveries, 1,000 IRQ0 deliveries at approximately 1 kHz, and 250 ms host suspension with coalescence. Directed checks cover UART and ATA deadlines and guest writes to IA32_TSC independent of board time. |
| Independent regression | 65 directed check groups passed on both hosts. WSL2 replayed 44 QEMU ROMs, the PIC reference, ATA write/flush/reopen and the wrapped Ethernet reference. The ATA and wrapped Ethernet probes passed on both hosts in both modes. The SD-BIOS binary matches the initial qualified ROM. |

The Linux PIT watchdog and scheduling limits are recorded with their reproduction commands and measured intervals. [Engineering log](EngineeringLog.md), [clock usage](ClockModes.md).

## Performance revision regression

The production code under test is `53c5632200051368bf69aaf73f7d18bff627a8fe`, compared to the pinned timing revision `fd448618847a48855dc4ff9e80a0bd717b4b9383`. The builds used the same Windows and Ubuntu WSL2 hosts and the same Release SDK and runtime.

| Check | Windows x64 | Ubuntu WSL2 x64 |
|---|---|---|
| Release build and directed regression | Zero warnings and errors. 66 groups passed. | Zero warnings and errors. 66 groups passed. |
| Arithmetic references | 7,296 native scalar vectors, 3,840 SoftFloat cases, 2,560 MPFR cases and 20 host x87 constants passed. | Same checks passed. The native scalar, SoftFloat and MPFR oracles regenerated byte-identical vectors. |
| Deterministic execution | Passed the directed timing and restart tests and the UART input IRQ replay at TSC 10,412. | Same. 44 ROMs and their applicable variants matched the pinned executable and passed QEMU comparisons. The Linux checkpoints through 900 million boundaries matched CPU state, time and serial output. |
| Stage 1 direct boot, both modes | Linux and BusyBox reached the serial shell and passed IRQ, process, privilege and arithmetic checks in both modes. The real-time two-second sleep measured 2.000 host seconds. | Same. The real-time sleep measured 2.006 host seconds. |
| Real-time clock and board | Exact Stopwatch scaling passed at 10 MHz. The 1 kHz IRQ and 20 Hz coalescence ROMs passed. | Exact Stopwatch scaling passed at 1 GHz. The same IRQ probes passed. |
| Firmware and persistent ATA | SD-BIOS POST, invalid boot-sector signature and BIOS service tests passed. Both modes passed ATA write, flush and reopen. | Same. NASM rebuilt the byte-identical BIOS ROM, and QEMU independently matched the ATA image and PIC snapshot. |
| Ethernet, both modes | Independent UDP loopback and native Windows ARP/NE2000 TAP exchange passed. The CLI released and reopened the adapter. | Independent UDP loopback and bidirectional raw frame exchange on private Linux TAP passed. The wrapped-ring QEMU reference also passed. |
| Stock Debian deterministic | SD-BIOS, packaged GRUB, stock kernel, serial login, native C, package installation, ICMP, SSH both ways, two normal shutdowns and cold ext4 persistence passed over native TAP. | Same production checks passed over private Linux TAP. |
| Stock Debian real time | SD-BIOS and GRUB reached systemd. The stock serial device wait timed out at guest monotonic 966.025 s and the getty dependency failed before login. | Same startup limit, with the device timeout at guest monotonic 888.819 s. |

The closed disposable images from both deterministic Debian replays also passed independent `debugfs` readback. This is the provisionally qualified stock Debian configuration on both hosts.

The exact test counts, clock probe data and release evidence are in the [engineering log](EngineeringLog.md). Use the [performance records](Performance.md) to reproduce the paired benchmarks.

## Cumulative execution-performance regression

Final production revision `3aaa05891afe01a08a01e55a1908444ce7a68faa` was built in Release on both supported hosts. The [execution performance record](ExecutionPerformance.md) contains the commands, exact comparison revisions, test counts and transcript hashes.

| Check | Windows x64 | Ubuntu WSL2 x64 |
|---|---|---|
| Architecturally directed and arithmetic reference checks | 70 groups, 7,296 native scalar vectors, 3,840 SoftFloat cases, 2,560 MPFR cases and 20 x87 constants passed. | Same counts. The native scalar, SoftFloat and MPFR vectors regenerated byte for byte. |
| Independent and deterministic execution | Directed timing, paging, interrupt and restart checks passed. UART input wake matched TSC 10,412. | Same, with 45 QEMU ROMs and exact pinned snapshots, an independent PIC comparison, and fixed Linux checkpoints through 900 million boundaries. |
| Stage 1, both clock modes | Linux and BusyBox passed serial shell, RAM, IRQ, process, privilege and arithmetic tests. The real-time sleep measured 2.000 host seconds. | Same. The real-time sleep measured 2.005 host seconds. |
| Real-time clocks and devices | Independent Stopwatch scaling, 1 kHz IRQ, 20 Hz suspension, COM1 echo and native TAP checks passed. A focused PIT-clocksource run passed the elapsed-time check. | Independent Stopwatch scaling, both IRQ probes, COM1 echo and private native TAP passed. |
| Firmware, ATA and Ethernet | Executable BIOS service tests, ATA write/flush/reopen and independent UDP Ethernet passed. | Same. NASM reproduced the initial ROM, and QEMU independently matched the ATA and wrapped Ethernet checks. |
| Stock Debian deterministic | Passed stock SD-BIOS and GRUB boot, authenticated serial login, C compile/run, verified Debian package, both ICMP and SSH directions over dedicated TAP, two normal shutdowns, cold restart and independent ext4 readback. | Same full result over private Linux TAP. |
| Stock Debian real time | Reached systemd. The serial device wait expired, the getty dependency failed and serial login stayed unavailable during the subsequent 120-second observation. | Same stock dependency failure. |

Deterministic timing is provisionally qualified for stock Debian on both hosts. Real-time stock Debian authentication, networking and cold persistence remain open. Final source acceptance is reserved to the owner.

An unrestricted Windows replay of the qualified baseline and a separate diagnostic build reproduced the serial-device timeout. Board time and PIC IRQ0 activity continued through the observed startup window. The replay adds diagnostic evidence for the outstanding real-time case. [Real-time userspace profiling](ExecutionPerformance.md#real-time-userspace-profiling).

The subsequent write-cache work passed 71 directed groups per host, focused pinned and QEMU paging comparisons under WSL2, and Windows Stage 1 in both modes. These are incremental results. The cumulative Stage 2 and dual-host acceptance replays remain open. [Write translation caching](ExecutionPerformance.md#write-translation-caching).

The retained write-cache Windows Release build also repeated the stock real-time serial-device timeout under unrestricted scheduling. No serial getty appeared in the 120-second follow-up. This run left authenticated serial, networking and cold persistence in stock real-time mode unverified. [Real-time userspace profiling](ExecutionPerformance.md#real-time-userspace-profiling).

The later instruction-page and string changes passed their focused Windows and WSL2 suites and pinned QEMU comparisons. The integrated Windows source passed 73 directed groups and matched the fixed ROM and Stage 1 observations. Cumulative stock Stage 2 acceptance remains open. [Instruction-page evidence](ExecutionPerformance.md#reuse-across-instruction-starts) and [REP evidence](ExecutionPerformance.md#direct-memory-access-for-string-operands).

At cumulative source `5b008d5ac9a3f919dd52e033cf216a205d3fbff7`, native Windows passed the full directed and arithmetic reference suites, Stage 1 in both modes, firmware, persistent ATA, the isolated native TAP and loopback tests, and host clock and wake checks. [Cumulative Windows checks](ExecutionPerformance.md#cumulative-windows-checks).

The same cumulative Windows CLI reproduced the stock real-time serial-device timeout. Coldplug finished and the udev daemon started afterward. No login appeared during the follow-up observation. Stock Debian real-time acceptance remains open. [Cumulative Windows stock replay](ExecutionPerformance.md#cumulative-windows-stock-realtime-replay).

The focused WSL2 cumulative run at `5b008d5ac9a3f919dd52e033cf216a205d3fbff7` passed 73 directed groups, four pinned and independent QEMU ROM comparisons and the fixed Stage 1 state and serial check. The final cumulative WSL2 qualification remains open. [Focused WSL2 checks](ExecutionPerformance.md#focused-cumulative-wsl2-checks).

The native Windows stock real-time replay at `f8ab38f593668d7f72a78dca86db30780adee73a` repeated the serial-device timeout. Udev began starting just before the deadline and reported ready 20.2 host seconds afterward. No serial login appeared during the follow-up. [Windows stock replay](ExecutionPerformance.md#cumulative-windows-stock-realtime-replay).

### Final native Windows core checks

The final Release archive at `31d16505fe48ad5197750d7dbf758d66d0ca1657` used production source `5b008d5ac9a3f919dd52e033cf216a205d3fbff7`. Windows passed 73 directed groups, 7,296 native scalar vectors, 3,840 SoftFloat cases, 2,560 MPFR cases and 20 independent x87 constants. The exact clock scaler passed at 10 MHz. The BIOS service fixtures, COM1, persistent ATA, UDP loopback and independent native TAP ARP and reopen checks passed. Both Stage 1 modes passed the serial shell, timer, process, privilege, integer and x87 tests. Real-time Linux measured 2.001345 guest seconds and 2.000 host seconds for its two-second sleep. All halted clock probes delivered their requested IRQ counts. The Windows 1 kHz runs observed 8–11 elapsed periods without delivery and the 250 ms pause case observed four.

CLI SHA-256 `189c9df38c85a7ec9ca562fec616dd406f14c47f20453cd933c5d4b857c69d88`. Checks SHA-256 `235183cf8858bbed2adf55dea1354177230cb351f884a73ca9698127a0d24dfb`. Core transcript SHA-256 `71913617e44e9109956dbf7af632d96615fab46fd55157872c811f4d7f5527f4`. Full Debian replays and cumulative performance comparisons have their own qualification records.

### Final WSL2 core checks

Ubuntu 24.04 WSL2 tested the same archive and production source with .NET SDK 10.0.401 and runtime 10.0.12. All 73 directed groups passed. The independent regenerated references passed 7,296 native scalar vectors in 47,050 executions, 3,840 SoftFloat cases and 2,560 MPFR cases. The 20 independent x87 constants passed. All 45 ROMs and their applicable variants passed the independent QEMU comparisons under the documented oracle rules and matched the pinned executable exactly. Fixed Linux runs matched CPU state, time and serial output through 40, 100, 450 and 900 million boundaries.

Both Stage 1 modes passed. The real-time two-second sleep measured 2.000710 guest seconds and 2.005 host seconds. Exact Stopwatch scaling passed at 1 GHz. Each 1 kHz run delivered 1,000 IRQs with 7–8 elapsed periods without delivery. Both 20 Hz runs delivered 20 IRQs, with four periods without delivery after the requested 250 ms suspension. UART wake replay matched deterministic TSC 10,412. NASM reproduced the BIOS ROM, and the executable BIOS, independent QEMU PIC and ATA comparisons, COM1, persistent ATA, UDP loopback and private native TAP checks passed.

CLI SHA-256 `980db9e912adc87396b8662f52f10d24e5c9140a3872c9921a2a7b088f19b35e`. Checks SHA-256 `e8a1f8e77e0e5dea5b7f3ac258081b6b47f02f0fc55433cb4ab5c5de0035bb2b`. Core transcript SHA-256 `f8d2e6839f08a365880140fc67ec40b7f924783e5d7b4aa1baf882a0534f6588`. The ROM transcript SHA-256 is `f5e4c5082eadd066558cfdc92d47e92e852c69ececf1d5d8730bc3f296d3d485` and the fixed Linux transcript SHA-256 is `9f399f7c9ef8116b4c9c461b4df79418ea51fdcd38928bcad2bcda355911f86d`.

### Default Debian deterministic verification replay

The first final Windows replay found the serial device after 471.063 host seconds, reached getty after 508.375 seconds and authenticated successfully. The subsequent harness query used `busctl` and failed because the fixture has no system bus socket. The harness closed the disposable guest before the application, network, shutdown and persistence checks. Its replacement queries the manager through the private socket using `systemctl show`. The WSL2 adjusted run using the original query was stopped before userspace so it could be replayed with the corrected harness. These attempts did not run the full Stage 2 checks. Windows harness transcript SHA-256 `d9be649397789a4cecc2732619636868b842ea7f0a7f93ebdd7c5b99b3a47aa5`. Startup timeline SHA-256 `669c2488d8981fcb8771e0eec4e22a6c0f11aa77352fc6d41e063532cf21afe2`. [Deadline query procedure](DebianFixture.md#serial-device-timeout-experiment).

The corrected Windows deterministic replay reached getty after 504.062 host seconds, authenticated 40.500 seconds after submitting the password, and confirmed the 90-second device deadline through the live manager. The guest compiled and ran C in 14.141 host seconds, installed and ran the verified Debian `hello` package, passed ICMP and authenticated SSH in both directions over native TAP, and halted normally. The second cold boot on the same disk reached getty after 504.359 seconds. Authentication took 47.422 seconds. The guest confirmed the 90-second deadline again, read the persisted ext4 marker, and halted normally. The Windows harness exited 0. Harness transcript SHA-256 `be504a3fc9dd5a44b9f075f5e38d6a49acb0779bb04f0486fdc8b72b797a931d`, startup timeline SHA-256 `a80bc8d9acd6be907348a6dd43055baefae01e8521c8edc20b45361e26517b49` and serial transcript SHA-256 `f229edb6b1171a355aa57486c9987a068fc7d512585de632a3cc2036c86dc6f5`.

The final WSL2 deterministic replay confirmed 90 seconds after each authenticated boot. The first getty appeared after 536.731 host seconds. The native guest C compile and run took 15.606 host seconds. The verified Debian `hello` package installed and ran, ICMP and authenticated SSH passed in both directions over private TAP, and the guest halted normally. The second cold boot on the same disposable disk reached getty after 528.560 seconds, read the persisted ext4 marker and halted normally again.

The outer Bash launcher returned 2 after the Python harness reported the second shutdown. The launcher file had been edited after this run started. A temporary launcher with the same edit and a mock foreground guest reproduced the same end-of-file parsing error after the mock guest completed. A fresh launch of the edited file passed. Harness transcript SHA-256 `051f6b1695ef2a5630d91f9ded60eb40ed3890e3309f9f2fe3189848d112a98d`, startup timeline SHA-256 `5c38bcee22ca6d38acf97e33d0b017ddeeedbc9e348e74087914ef5ee99502d7` and serial transcript SHA-256 `54a6aea7d9e478170e282627214f40e6dad2d0b921fcde238f2a3ee6e17d70ac`.

Independent e2fsprogs 1.47.0 read the persisted marker on both closed deterministic disks and reported clean filesystem checks. The same verification confirmed both template digests, the embedded GRUB prefix, the exact drop-in, and matching kernel, initramfs, systemd binary and serial-getty service files. Offline transcript SHA-256 `d948e6435f360565fdef18be2137248ee1437d01b13dad3efa31805899c085f6`.

### Default Debian real-time verification replay

The frozen cumulative source reached systemd on both hosts. The stock serial-device job expired after 90.656 host seconds on Windows and 90.536 host seconds on WSL2. Neither guest presented a login during the next 120 host seconds. The WSL2 replay selected PIT, reached `/init` at 475.745 host seconds and queued the device job at 665.823. Coldplug completed 0.840 seconds after expiry, and udev reported ready 42.012 seconds after expiry. The recorded guest monotonic interval from `/init` to queuing the job was 189.835 seconds and the corresponding host interval was 190.078 seconds. Authentication, Debian networking and cold persistence remain unverified in default real-time mode. WSL2 timeline SHA-256 `0778633a9db6b6d33343b13a580d6d2303bd2a4cf2194c69e51c6efaad748c6c`, serial transcript SHA-256 `8856cdda61bd4e9181699d442c8004815dfd6db0c4ce8d848fb8d7b1b62d0368` and harness SHA-256 `c1ef3cabf7cda536d26b4a21865be3e0a792df78d5922228482589f5727a96ab`. [Windows stock replay](ExecutionPerformance.md#cumulative-windows-stock-real-time-replay).

### Timeout-adjusted Debian real time

The native Windows replay at production source `5b008d5ac9a3f919dd52e033cf216a205d3fbff7` used the separate 300-second configuration. The console displayed the five-minute device job limit. Udev reported ready 112.813 host seconds after systemd queued the `ttyS0` device job. Systemd found the device after 171.906 seconds, and the first serial login prompt appeared 859.235 host seconds after launch. The harness reached the password prompt. It was still waiting for authentication when the observer closed the disposable guest 613.8 host seconds after the login prompt. The guest's persistent journal recorded 51.521 guest CPU seconds for the first serial getty and a normal service exit and restart 66.522 guest seconds after starting it. The next attempt permits one retry at a fresh login prompt. Authenticated operation remains under test. Timeline SHA-256 through the first login prompt `98704493baa303402e8b7aa5f3b4328e25d47432646c8ed23bd2be2efaab4a7a`. Serial transcript SHA-256 `fce01506a5b6529fd3da64fd5c7051ad04add6e69ef1b8ca35e8112acd0ac95c`. [Adjusted fixture procedure](DebianFixture.md#serial-device-timeout-experiment).

The fresh Windows retry found the serial device 156.406 host seconds after systemd queued the job and reached getty after 835.016 seconds from launch. The first password submission reached a fresh getty prompt after 66.031 host seconds. Debian explicitly reported `Login timed out` during the second submission and the harness exited with status 1. The extended device deadline allowed getty to start on both runs. The timed-out authentication left the live unit query, Debian application and networking checks, normal shutdown and cold persistence unverified in adjusted real time on Windows. The image used the stock 60-second login policy. Harness SHA-256 `4e7bf5a261439943642fb6febe5649128be388fd5deab7245302898394d5130c`, timeline SHA-256 `632302812697575084a7b17106c77768aef14d0d8738c6726bf9f45e90d2375c` and serial transcript SHA-256 `2de55529f0947c2811599ca20e05f7c9843a148876d408635c6c89277b20be0d`.

The WSL2 retry showed the five-minute device limit, found the device 172.640 host seconds after it was queued and reached getty after 931.179 seconds from launch. The first password submission reached a fresh prompt after 65.116 host seconds. Debian reported `Login timed out` during the second submission and the harness exited 1. The closed disposable images' journals recorded 54.264 and 49.326 guest CPU seconds for the first getty instances on Windows and WSL2 respectively, followed by service restarts after 67.788 and 71.919 guest monotonic seconds. No successful PAM session appeared in those journal records. These observations establish the stock login deadline as the next barrier after device discovery. The tests did not isolate the time spent inside yescrypt from the other login work. WSL2 harness SHA-256 `55fd72104615fbe9139e193daeb47c9e824cfcd455049beafffb11a6544fa7eb`, timeline SHA-256 `ac5513563ba96fb1e043d25a96443de9e21696451f09a88cccdf5c995c5a2a95` and serial transcript SHA-256 `7cdb60346437eaed1217412a2d4597239788d6573f5d299f206b0118ec83a0e6`.

## Final paged-store production revision

The Windows and WSL2 qualification archive uses exact production revision `f6fd9c5d2060d22527d23e9d60794b1ef32ef63b`. The separate paged call preserves the earlier paging and split-store semantics and addresses the Windows unpaged regression. The previous sections retain the evidence for the frozen reference `5b008d5`. [Performance and architectural evidence](ExecutionPerformance.md#separate-paged-store-call-experiment).

### Final Windows core

Native Windows Release passed all 73 directed groups, 7,296 native scalar vectors in 47,050 executions, 3,840 SoftFloat cases, 2,560 MPFR cases, and 20 independent x87 constants. The executable BIOS and exact 10 MHz clock conversion passed. COM1, persistent ATA, independent UDP loopback, native TAP and adapter reopen passed in both modes. Serial wake matched deterministic TSC 10,412. The three 1 kHz probes delivered all 1,000 IRQs each, with 5–7 elapsed periods without delivery. The paused 20 Hz probe delivered all 20 requested IRQs with four coalesced periods.

Both direct Linux Stage 1 modes passed the serial shell, timer, process isolation, privilege, integer and x87 checks. The real-time two-second sleep measured 2.002608 guest seconds and 2.000 host seconds. CLI SHA-256 `8ea4c49c767f06e1c9fa8c881d17bd517bd28e70a412aaf65d6a95adb4d72eab`, checks SHA-256 `f65bb86e860f45dbd9594bb4e81cb5f22b60cb3e6400c89e5e3210b370f944d3`, and core transcript SHA-256 `5c72336caca0a37f0140ed1f4c580f4f4c389985a8c1c883da2abf3b5ec20bf6`.

### Final WSL2 core

Ubuntu 24.04 WSL2 Release passed all 73 directed groups. The independently regenerated references passed 7,296 native scalar vectors in 47,050 executions, 3,840 SoftFloat cases and 2,560 MPFR cases. All 20 independent x87 constants passed. The 45 ROMs and applicable variants passed the independent QEMU checks and matched the pinned executable. Deterministic Linux state, time and serial matched at 40, 100, 450 and 900 million boundaries. NASM reproduced the BIOS ROM. The executable BIOS, independent QEMU PIC and ATA, COM1, persistent ATA, UDP loopback and private native TAP checks passed.

Both Stage 1 clock modes passed. The real-time two-second sleep measured 2.000846 guest seconds and 2.005 host seconds. Exact Stopwatch scaling passed at 1 GHz. Each 1 kHz run delivered 1,000 IRQs with seven elapsed periods without delivery. The 20 Hz tests delivered all 20 IRQs, with four coalesced periods in the 250 ms suspension case. Serial wake matched deterministic TSC 10,412.

CLI SHA-256 `5f8069556dd1538a3c8bc5671bb6f3ade079b5f7cfc724c939e27f2996f6f3a9`, checks SHA-256 `9991ffe8ffd9dd8993af5c299df919862c6571006d80a7f18eaeee7db3eb6dd1`, and core transcript SHA-256 `f73547fe3cf497c11413195cd219175d053adbd30581172242a97fc66bfa08d9`. The ROM and fixed Linux transcript digests match the preceding WSL2 core run. The final Turtel Debian runs use these qualified production binaries.

## Turtel real-time Debian configuration

This configuration uses frozen production `f6fd9c5d2060d22527d23e9d60794b1ef32ef63b`, the official Debian 12 i386 kernel and two guest settings. The 300-second serial-device job timeout enables discovery. The 180-second deadline in `/etc/login.defs` lets the normal PAM authentication finish. The default and device-only fixtures retain their separate results above. [Fixture settings and reproduction](DebianFixture.md#turtel-real-time-configuration).

On the first Windows cold boot, SD-BIOS and GRUB reached getty after 868.766 host seconds. Systemd found the device 165.219 seconds after queuing it. The stock credential authenticated on the first attempt in 66.032 host seconds. The shell confirmed the live 300-second device deadline and the 180-second login setting. The guest compiled and ran C in 23.297 host seconds, installed and ran the verified Debian `hello` package, passed ICMP and authenticated SSH in both directions over the dedicated native TAP, and halted normally.

The same disk cold-booted through SD-BIOS and GRUB again. Getty appeared after 835.656 host seconds, and the normal serial login authenticated on the first attempt in 69.359 seconds. The shell confirmed both timeouts and read the saved ext4 marker. The second normal shutdown completed, and the Windows harness exited 0. Harness SHA-256 `386f8820019987cf76f82315f9746efe3f2d8dfa5d9edcf80f87bd52cfe97ca9`, timeline SHA-256 `ec55fd381e92c4923bd735261b2fafafa0c431eaad909dda25147c6354b07603` and serial transcript SHA-256 `e1461a2250ff408f85cc1d8fd4627f76fd54537f0eb168b575717f70eecd4e00`.

The five serial shell round trips measured a 0.125-second median, ranging from 0.125 to 0.141 seconds. The three nominal five-second guest sleeps measured 5.330, 5.510 and 5.250 guest seconds against 5.344, 5.500 and 5.250 host seconds. Linux had selected PIT after the TSC watchdog check. The measured intervals include launching the guest sleep process and serial observation. The paired guest and host readings agree within 0.014 seconds in these probes.

On WSL2 the same fixture reached getty through SD-BIOS and GRUB after 899.947 host seconds. Systemd found the serial device 161.194 seconds after queuing it. The first serial login authenticated in 76.654 seconds on its first attempt and confirmed both timeouts. Native C compilation and execution took 26.204 host seconds. The guest installed and ran the verified Debian `hello` package, passed ICMP and authenticated SSH in both directions over private native TAP, and halted normally.

Five WSL2 serial shell round trips took a median 0.132 seconds, ranging from 0.121 to 0.143 seconds. Linux selected PIT. The three guest sleeps measured 5.330, 5.450 and 5.260 guest seconds against 5.337, 5.455 and 5.265 host seconds. The elapsed readings agree within 0.007 seconds.

The WSL2 cold restart reached getty after 920.562 host seconds. Authentication took 81.992 seconds on the first attempt. The shell checked both settings and read the marker. The second normal shutdown completed, and the harness exited 0. Harness SHA-256 `a069c7bbb4af4ada6ac887c0babd705a334c9f84c0776b55841da61ca373ca5c`, timeline SHA-256 `59d4f2a254d3c74d211b8f2aee865ccc5191b7587dbf7671b28529815107cbf3` and serial transcript SHA-256 `a55462847437beef6ed85fc2fd5a52f3a1b8e2543bca241350489e73d32126b1`.

Independent e2fsprogs 1.47.0 read the marker and both timeout settings on the two closed disks and reported clean ext4 filesystems. The tool verified the stock and Turtel template digests, matching embedded GRUB regions, and matching kernel, initramfs, systemd, login executable, getty service, password database and PAM files. All thirteen ext4 block differences between the two templates mapped to the two configuration files, their directories or filesystem metadata. Independent verification SHA-256 `1d61cd628ed9c12c2efe82277ad9ee0af34bee4bcb9811b5685877769b55aabc`.

Real-time Stage 2 is provisionally qualified with the Turtel configuration on native Windows and Ubuntu WSL2. The default image keeps its deterministic qualification and remains the permanent compatibility reference. The measured cold boots took about 14–15 minutes to getty on this host, followed by approximately one minute of authentication. Final human source acceptance and release publication remain owner decisions.
