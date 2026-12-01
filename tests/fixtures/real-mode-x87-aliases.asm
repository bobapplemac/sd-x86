bits 16
org 0

    fninit
    fld1
    fldz
    db 0xdc, 0xd1                  ; FCOM ST(1)
    fnstsw ax
    mov [0x200], ax
    db 0xdc, 0xd9                  ; FCOMP ST(1)
    fnstsw ax
    mov [0x202], ax
    fldz
    db 0xde, 0xd1                  ; FCOMP ST(1)
    fnstsw ax
    mov [0x204], ax

    fldz
    db 0xdd, 0xc9                  ; FXCH ST(1)
    fst dword [0x208]
    mov ebx, [0x208]
    db 0xdf, 0xc9                  ; FXCH ST(1)
    fst dword [0x208]
    mov ecx, [0x208]
    db 0xdf, 0xd1                  ; FSTP ST(1)
    fst dword [0x208]
    mov edx, [0x208]
    fld1
    db 0xdf, 0xd9                  ; FSTP ST(1)
    fst dword [0x208]
    mov esi, [0x208]
    fldz
    db 0xd9, 0xd9                  ; FSTP ST(1)
    fst dword [0x208]
    mov edi, [0x208]
    fld1
    db 0xdf, 0xc1                  ; FFREEP ST(1)
    fnstenv [0x210]
    mov bp, [0x214]                ; both tags empty

    fninit
    fld1
    fldz
    ffree st0
    db 0xd9, 0xd9                  ; empty source, retain the live destination and pop
    fnstsw ax
    mov [0x206], ax
    fst dword [0x208]
    mov eax, [0x208]
    jmp 0xf000:0x0800

times 0x0800-($-$$) db 0
    hlt

times 0xfff0-($-$$) db 0
    jmp 0xf000:0

times 0x10000-($-$$) db 0
