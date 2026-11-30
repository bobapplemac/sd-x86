bits 16
org 0

    mov dx, 0x3ff
    mov al, 0x5a
    out dx, al
    in al, dx
    mov [0x200], al

    mov dx, 0x3fb
    mov al, 0x83
    out dx, al
    mov dx, 0x3f8
    mov al, 1
    out dx, al
    inc dx
    mov al, 0
    out dx, al
    in al, dx
    mov [0x201], al
    dec dx
    in al, dx
    mov [0x202], al

    mov dx, 0x3fb
    mov al, 3
    out dx, al
    mov dx, 0x3fa
    mov al, 0xc1
    out dx, al
    in al, dx
    mov [0x203], al
    mov dx, 0x3fd
    in al, dx
    mov [0x204], al
    mov dx, 0x3fc
    mov al, 0x1f
    out dx, al
    in al, dx
    mov [0x205], al
    mov dx, 0x3fe
    in al, dx
    and al, 0xf0
    mov [0x206], al
    cmp al, 0xf0
    jmp 0xf000:0x0800

times 0x0800-($-$$) db 0
    hlt

times 0xfff0-($-$$) db 0
    jmp 0xf000:0

times 0x10000-($-$$) db 0
