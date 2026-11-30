bits 16
org 0

    mov eax, 0xdeadbe00
    mov cl, 0x80
    movsx edx, cl
    movzx edi, cl
    mov ax, 0xfffe
    imul ax, ax, -3
    mov [0x0200], ax
    mov ax, 0xff80
    mov bl, 7
    idiv bl
    mov [0x0202], ax
    mov eax, 0x80000000
    mov ebx, 3
    mul ebx
    mov [0x0204], eax
    cmp edx, 1
    cmovz esi, edi
    setnz ch
    jmp 0xf000:0x0800

times 0x0800-($-$$) db 0
    hlt

times 0xfff0-($-$$) db 0
    jmp 0xf000:0

times 0x10000-($-$$) db 0
