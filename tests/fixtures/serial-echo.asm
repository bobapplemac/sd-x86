bits 16
org 0

    mov dx, 0x3fb
    mov al, 0x83
    out dx, al
    mov dx, 0x3f8
    mov al, 1
    out dx, al
    inc dx
    xor al, al
    out dx, al
    mov dx, 0x3fb
    mov al, 3
    out dx, al

receive:
    mov dx, 0x3fd
    in al, dx
    test al, 1
    jz receive
    mov dx, 0x3f8
    in al, dx
    out dx, al
    hlt

times 0xfff0-($-$$) db 0
    jmp 0xf000:0

times 0x10000-($-$$) db 0
