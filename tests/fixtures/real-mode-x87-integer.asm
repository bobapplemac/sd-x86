bits 16
org 0

    xor edx, edx
    fninit
    fld dword [cs:positive_half]
    fist word [0x200]              ; nearest-even rounds 1.5 to 2
    fldcw [cs:round_down]
    fistp dword [0x202]            ; downward rounds 1.5 to 1
    fild qword [cs:smallest_i64]
    fistp qword [0x220]
    mov esi, [0x220]
    mov edi, [0x224]

    fld dword [cs:negative_half]
    frndint                        ; -1.5 rounds down to -2
    fiadd word [cs:three]
    fistp word [0x206]             ; -2 + 3 = 1
    fild dword [cs:overflow_i16]
    fistp word [0x230]             ; masked invalid stores integer indefinite
    mov bx, [0x230]
    xor eax, eax
    fnstsw ax
    and eax, 0x3f                  ; precision and invalid flags remain set
    cmp bx, 0x8000
    jmp 0xf000:0x0800

positive_half: dd 1.5
negative_half: dd -1.5
round_down: dw 0x077f
smallest_i64: dq 0x8000000000000000
overflow_i16: dd 0x8000
three: dw 3

times 0x0800-($-$$) db 0
    hlt

times 0xfff0-($-$$) db 0
    jmp 0xf000:0

times 0x10000-($-$$) db 0
