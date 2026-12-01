bits 16
org 0

    mov sp, 0x9000
    xor dx, dx
    mov al, 0x79
    add al, 0x28
    daa
    lahf
    mov [0x200], ax
    mov al, 0x35
    sub al, 0x47
    das
    lahf
    mov [0x202], ax
    mov ax, 0x010a
    sahf
    aaa
    mov [0x204], ax
    pushf
    pop di
    and di, 0x11
    mov ax, 0x010b
    sahf
    aas
    mov [0x206], ax
    pushf
    pop si
    and si, 0x11
    mov al, 0x37
    aam 7
    mov cx, ax
    aad 7
    mov bp, ax
    mov bx, 0x1041
    sahf
    cmc
    lahf
    mov dx, ax
    mov bx, 0xffff
    mov byte [0x0020], 0x7b
    mov al, 0x21
    xlat                           ; wrapped BX + AL = 20h
    mov bx, 0x9060
    cmp bx, bx
    jmp finish

times 0x0800-($-$$) db 0
finish:
    hlt

times 0xfff0-($-$$) db 0
    jmp 0xf000:0

times 0x10000-($-$$) db 0
