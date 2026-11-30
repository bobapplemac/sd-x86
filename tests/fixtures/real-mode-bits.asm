bits 16
org 0

    mov word [0x200], 0x8000
    mov dword [0x204], 0
    mov bx, -1
    btr word [0x202], bx
    setc ch
    mov ebx, 33
    lock bts dword [0x200], ebx
    bsf edx, dword [0x204]
    bsr edi, dword [0x204]
    mov eax, 0x12345678
    bswap eax
    mov ebp, 0xabcdef01
    mov cl, 4
    shrd ebp, eax, cl
    shld eax, ebp, 4
    cmp edx, 1
    jmp 0xf000:0x0800

times 0x0800-($-$$) db 0
    hlt

times 0xfff0-($-$$) db 0
    jmp 0xf000:0

times 0x10000-($-$$) db 0
