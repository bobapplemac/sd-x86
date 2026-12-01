bits 16
org 0

    xor edx, edx
    fninit
    fbld [cs:packed]
    fxam                           ; negative normal
    fnstsw ax
    mov bx, ax
    fbstp [0x200]
    mov si, [0x208]

    fninit
    fld1
    fldz
    stc
    fcmovnb st0, st1                ; condition is false, ST(0) remains zero
    ftst
    fnstsw ax
    mov cx, ax
    fcmovb st0, st1                 ; condition is true, ST(0) becomes one
    ftst
    fnstsw ax
    mov dx, ax
    fild qword [cs:bcd_overflow]
    fbstp [0x230]                   ; 19 digits, masked invalid
    mov edi, [0x234]
    mov bp, [0x238]
    cmp bp, 0xffff
    jmp 0xf000:0x0800

packed: db 0x89, 0x67, 0x45, 0x23, 0x01, 0x89, 0x67, 0x45, 0x23, 0x80
bcd_overflow: dq 1000000000000000000

times 0x0800-($-$$) db 0
    hlt

times 0xfff0-($-$$) db 0
    jmp 0xf000:0

times 0x10000-($-$$) db 0
