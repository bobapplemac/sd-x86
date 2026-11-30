bits 16
org 0

    xor edx, edx
    fninit
    fld tword [cs:halfway_single]
    fst dword [0x200]               ; tie to even
    fldcw [cs:round_up]
    fstp dword [0x204]              ; round toward positive infinity
    fldcw [cs:nearest]

    fld tword [cs:smallest_double]
    fstp qword [0x220]
    mov esi, [0x220]
    mov edi, [0x224]
    fld tword [cs:largest_extended]
    fstp dword [0x230]
    mov ebp, [0x230]
    xor eax, eax
    fnstsw ax
    and eax, 0x3f
    cmp ebp, 0x7f800000
    jmp 0xf000:0x0800

halfway_single: dq 0x8000008000000000
                dw 0x3fff
smallest_double: dq 0x8000000000000000
                 dw 0x3bcd
largest_extended: dq 0xffffffffffffffff
                  dw 0x7ffe
nearest: dw 0x037f
round_up: dw 0x0b7f

times 0x0800-($-$$) db 0
    hlt

times 0xfff0-($-$$) db 0
    jmp 0xf000:0

times 0x10000-($-$$) db 0
