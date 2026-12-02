bits 16
org 0

ROM_SEGMENT   equ 0xf000
EBDA_SEGMENT  equ 0x9fc0
LOW_RAM_END   equ 0x9fc00
ROM_ALIAS     equ 0xffff0000
BOOT_ADDRESS  equ 0x7c00
BOOT_DRIVE    equ 0x80
COM1          equ 0x3f8

; Real-mode INT pushes FLAGS, CS and IP. The handlers then save BP and use it
; to address the return FLAGS that IRET restores.
INTERRUPT_FLAGS equ 6

; INT 13h pushes the 32-bit general registers below saved BP. Return register
; values are written into these slots before POPAD.
SAVED_AX equ -4
SAVED_AH equ SAVED_AX + 1
SAVED_CX equ -8
SAVED_DX equ -12
SAVED_BX equ -16

; BIOS Data Area in segment zero.
BDA_COM1       equ 0x400
BDA_EBDA       equ 0x40e
BDA_EQUIPMENT  equ 0x410
BDA_MEMORY_KB  equ 0x413
BDA_KEY_HEAD   equ 0x41a
BDA_KEY_TAIL   equ 0x41c
BDA_VIDEO_MODE equ 0x449
BDA_COLUMNS    equ 0x44a
BDA_VIDEO_SIZE equ 0x44c
BDA_CURSOR     equ 0x450
BDA_CURSOR_TYPE equ 0x460
BDA_TICKS      equ 0x46c
BDA_MIDNIGHT   equ 0x470
BDA_DISK_COUNT equ 0x475
BDA_ROWS       equ 0x484

; Private state in the reserved 1 KiB EBDA.
RAM_TOP          equ 0x04
DISK_SECTORS     equ 0x08
DISK_CYLINDERS   equ 0x0c
DISK_HEADS       equ 0x0e
DISK_TRACK       equ 0x10
DISK_LAST_STATUS equ 0x12
KEY_PENDING      equ 0x13
KEY_BYTE         equ 0x14
IDENTIFY_BUFFER  equ 0x100

%macro vector 2
    mov word [4 * %1], %2
    mov word [4 * %1 + 2], ROM_SEGMENT
%endmacro

post:
    cli
    cld
    xor ax, ax
    mov ss, ax
    mov sp, BOOT_ADDRESS
    mov ds, ax
    mov es, ax
    mov gs, ax
    in al, 0x92
    and al, 0xfe
    or al, 2
    out 0x92, al

    xor di, di
    mov cx, 256
    mov ax, unsupported
    mov dx, ROM_SEGMENT
.default_vectors:
    stosw
    xchg ax, dx
    stosw
    xchg ax, dx
    loop .default_vectors

    vector 0x08, timer_interrupt
    vector 0x10, video_service
    vector 0x11, equipment_service
    vector 0x12, memory_service
    vector 0x13, disk_service
    vector 0x15, system_service
    vector 0x16, keyboard_service
    vector 0x19, restart_boot
    vector 0x1a, clock_service
    vector 0x1c, ignore_interrupt

    xor ax, ax
    mov di, 0x400
    mov cx, 128
    rep stosw
    mov ax, EBDA_SEGMENT
    mov fs, ax
    mov es, ax
    xor ax, ax
    xor di, di
    mov cx, 512
    rep stosw
    mov byte [es:0], 1
    mov es, ax
    mov word [BDA_COM1], COM1
    mov word [BDA_EBDA], EBDA_SEGMENT
    mov word [BDA_EQUIPMENT], 0x0202 ; one serial port and an x87
    mov word [BDA_MEMORY_KB], LOW_RAM_END / 1024
    mov word [BDA_KEY_HEAD], 0x1e
    mov word [BDA_KEY_TAIL], 0x1e
    mov byte [BDA_VIDEO_MODE], 3
    mov word [BDA_COLUMNS], 80
    mov word [BDA_VIDEO_SIZE], 4000
    mov word [BDA_CURSOR_TYPE], 0x0607
    mov byte [BDA_ROWS], 24

    call read_memory_size
    call initialize_serial
    call initialize_interrupts
    mov si, banner
    call print_message
    sti
    call identify_disk
    jc no_disk
    mov byte [BDA_DISK_COUNT], 1
    jmp boot_disk

restart_boot:
    cli
    cld
    xor ax, ax
    mov ss, ax
    mov sp, BOOT_ADDRESS
    mov ds, ax
    mov es, ax
    mov ax, EBDA_SEGMENT
    mov fs, ax
    sti

boot_disk:
    xor eax, eax
    mov cx, 1
    mov di, BOOT_ADDRESS
    call ata_read
    jc read_failed
    cmp word [BOOT_ADDRESS + 510], 0xaa55
    jne bad_signature
    mov si, boot_message
    call print_message

    xor ax, ax
    mov ds, ax
    mov es, ax
    mov fs, ax
    mov gs, ax
    mov dl, BOOT_DRIVE
    jmp 0:BOOT_ADDRESS

no_disk:
    mov si, no_disk_message
    jmp halt_with_message
read_failed:
    mov si, read_failed_message
    jmp halt_with_message
bad_signature:
    mov si, bad_signature_message
halt_with_message:
    call print_message
    cli
.halt:
    hlt
    jmp .halt

ignore_interrupt:
    iret

unsupported:
    push bp
    mov bp, sp
    mov ah, 0x86
    or word [ss:bp+INTERRUPT_FLAGS], 1
    pop bp
    iret

banner:               db "SDx86-BIOS POST", 13, 10, 0
boot_message:         db "SDx86-BIOS boot drive 80h", 13, 10, 0
no_disk_message:      db "SDx86-BIOS no ATA disk", 13, 10, 0
read_failed_message:  db "SDx86-BIOS boot sector read failed", 13, 10, 0
bad_signature_message: db "SDx86-BIOS invalid boot signature", 13, 10, 0

%include "console.inc"
%include "system.inc"
%include "disk.inc"

times 0xfff0 - ($ - $$) db 0
    jmp ROM_SEGMENT:post
times 0x10000 - ($ - $$) db 0
