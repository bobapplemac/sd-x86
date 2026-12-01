bits 16
org 0

    fninit
    fld dword [cs:signalling_nan]
    fnstsw ax
    and ax, 0x3f                   ; masked invalid on loading an IEEE sNaN
    mov [0x200], ax
    fstp dword [0x210]
    mov ebx, [0x210]               ; quieted payload

    fninit
    fld tword [cs:unsupported]
    fld1
    faddp st1, st0
    fnstsw ax
    and ax, 0x3f
    mov [0x202], ax
    fstp tword [0x220]
    mov ecx, [0x224]
    xor edx, edx
    mov dx, [0x228]                ; negative indefinite

    fninit
    fld tword [cs:minimum_denormal]
    fldz
    faddp st1, st0
    fnstsw ax
    and ax, 0x3f
    mov [0x204], ax                ; denormal operand, exact result
    fstp tword [0x220]
    mov esi, [0x220]

    fninit
    fldz
    fchs
    fld1
    fdivrp st1, st0
    fnstsw ax
    and ax, 0x3f
    mov [0x206], ax                ; divide-by-zero leading to negative infinity
    fstp dword [0x210]
    mov ebp, [0x210]
    jmp 0xf000:0x0800

signalling_nan: dd 0x7f800003
unsupported: dq 0x4000000000000000
    dw 0x3fff
minimum_denormal: dq 1
    dw 0

times 0x0800-($-$$) db 0
    hlt

times 0xfff0-($-$$) db 0
    jmp 0xf000:0

times 0x10000-($-$$) db 0
