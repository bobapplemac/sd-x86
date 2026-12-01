bits 16
org 0

    cli
    cld
    xor ax, ax
    mov ds, ax
    mov es, ax
    mov ss, ax
    mov sp, 0x9000
    mov dx, 0x3f6
    mov al, 2
    out dx, al                      ; poll this fixture with disk IRQ disabled
    mov dx, 0x1f6
    mov al, 0xe0
    out dx, al
    inc dx
    mov al, 0xec
    out dx, al
    call wait_data
    mov dx, 0x1f0
    mov di, 0x400
    mov cx, 256
    rep insw
    test word [0x400+49*2], 0x200
    jz failed
    cmp dword [0x400+60*2], 4096
    jne failed

    call select_test_sectors
    mov al, 0x20
    out dx, al
    mov di, 0x800
    call read_sector
    call read_sector
    call wait_idle
    cmp word [0x800], 0
    jne check_persisted
    cmp word [0xa00], 0
    jne failed

    call select_test_sectors
    mov al, 0x30
    out dx, al
    push ds
    push cs
    pop ds
    mov si, payload
    call write_sector
    call write_sector
    pop ds
    call wait_idle
    mov al, 0xe7
    out dx, al
    call wait_idle
    mov bl, 'W'
    jmp report

check_persisted:
    mov di, 0x800
    mov ax, 0x58a5
    mov cx, 256
    repe scasw
    jne failed
    mov ax, 0x395c
    mov cx, 256
    repe scasw
    jne failed
    mov bl, 'R'
    jmp report

select_test_sectors:
    mov dx, 0x1f2
    mov al, 2
    out dx, al
    inc dx
    mov al, 3                       ; LBA 3, followed by 4
    out dx, al
    inc dx
    xor al, al
    out dx, al
    inc dx
    out dx, al
    inc dx
    mov al, 0xe0
    out dx, al
    inc dx
    ret

read_sector:
    call wait_data
    mov dx, 0x1f0
    mov cx, 128
    rep insd
    ret

write_sector:
    call wait_data
    mov dx, 0x1f0
    mov cx, 256
    rep outsw
    ret

wait_data:
    mov dx, 0x1f7
.poll:
    in al, dx
    test al, 0x80
    jnz .poll
    test al, 1
    jnz failed
    test al, 8
    jz .poll
    ret

wait_idle:
    mov dx, 0x1f7
.poll:
    in al, dx
    test al, 0x88
    jnz .poll
    test al, 1
    jnz failed
    ret

failed:
    mov bl, 'F'
report:
    mov dx, 0x3fb
    mov al, 0x80
    out dx, al                      ; DLAB
    mov dx, 0x3f8
    mov al, 1
    out dx, al
    inc dx
    xor al, al
    out dx, al
    mov dx, 0x3fb
    mov al, 3
    out dx, al
    mov dx, 0x3f8
    mov al, bl
    out dx, al
    mov dx, 0x3fd
.serial:
    in al, dx
    test al, 0x40
    jz .serial
    xor al, al
    cmp bl, 'F'
    sete al
    mov dx, 0x501                   ; optional QEMU test exit device
    out dx, al
    cli
    hlt

payload:
    times 256 dw 0x58a5
    times 256 dw 0x395c

times 0xfff0-($-$$) db 0
    jmp 0xf000:0
times 0x10000-($-$$) db 0
