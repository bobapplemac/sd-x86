bits 16
org 0

    mov ecx, 0xface0002
    xor edx, edx
    xor eax, eax
    xor ebx, ebx
equal_loop:
    lea bx, [bx+1]
    loope equal_loop
    jcxz low_word_zero
    mov eax, 1
low_word_zero:
    jecxz finished

    mov ecx, 0x10002
    cmp eax, 1                    ; LOOPE and LOOPNE observe ZF without changing it.
    a32 loopne taken
    mov edx, 1
taken:
    mov [0x200], ecx
    mov ecx, 0x12340001
    loop finished
    mov [0x204], ecx
finished:
    jmp 0xf000:0x0800

times 0x0800-($-$$) db 0
    hlt

times 0xfff0-($-$$) db 0
    jmp 0xf000:0

times 0x10000-($-$$) db 0
