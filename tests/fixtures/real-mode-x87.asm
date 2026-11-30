bits 16
org 0

    xor edx, edx
    fninit
    fld1
    fld dword [cs:three]
    fdivp st1, st0
    fstp tword [0x200]
    fnstsw ax
    mov bx, ax
    mov ax, [0x208]
    jmp 0xf000:0x0800

three: dd 3.0

times 0x0800-($-$$) db 0
    hlt

times 0xfff0-($-$$) db 0
    jmp 0xf000:0

times 0x10000-($-$$) db 0
