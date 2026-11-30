bits 16
org 0

    fninit
    fld1
    fldz
    fnsave [0x300]
    fnstsw ax
    mov bx, ax
    frstor [0x300]
    fnstsw ax
    mov cx, ax
    fstp tword [0x210]
    fstp tword [0x200]

    fld1
    fldz
    o32 fnsave [0x380]
    o32 frstor [0x380]
    fnstsw ax
    mov dx, ax
    mov si, [0x384]
    mov di, [0x388]
    mov bp, [0x414]                ; untouched address beyond the 108-byte image
    cmp cx, dx
    jmp 0xf000:0x0800

times 0x0800-($-$$) db 0
    hlt

times 0xfff0-($-$$) db 0
    jmp 0xf000:0

times 0x10000-($-$$) db 0
