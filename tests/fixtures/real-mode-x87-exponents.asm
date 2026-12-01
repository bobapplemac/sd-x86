bits 16
org 0

    xor edx, edx
    fninit
    fild word [cs:three]
    fild word [cs:negative_seven]
    fprem
    fnstsw ax
    mov bx, ax                     ; |q| = 2, C3 set
    fistp word [0x200]
    fstp st0

    fild word [cs:three]
    fld dword [cs:seven_and_half]
    fprem1                         ; 7.5 / 3 ties, even quotient is 2
    fnstsw ax
    and ax, 0x0400                 ; check completion independently of quotient flags
    mov cx, ax
    fstp dword [0x204]
    fstp st0

    fild word [cs:three]
    fld tword [cs:huge]
    fprem
    fnstsw ax
    and ax, 0x0400                 ; models may choose different partial steps
    mov si, ax
reduce:
    fprem
    fnstsw ax
    test ax, 0x0400
    jnz reduce
    fistp word [0x202]
    fstp st0

    fild word [cs:negative_twelve]
    fxtract                        ; ST(0) = -1.5, ST(1) = 3
    fst qword [0x220]
    mov edi, [0x224]
    fscale
    fistp word [0x228]
    mov dx, [0x228]
    fistp word [0x22a]
    mov bp, [0x22a]
    cmp dx, -12
    jmp 0xf000:0x0800

three: dw 3
negative_seven: dw -7
negative_twelve: dw -12
seven_and_half: dd 7.5
huge: dq 0x8800000000000000
      dw 0x4077                   ; 1.0625 * 2^120

times 0x0800-($-$$) db 0
    hlt

times 0xfff0-($-$$) db 0
    jmp 0xf000:0

times 0x10000-($-$$) db 0
