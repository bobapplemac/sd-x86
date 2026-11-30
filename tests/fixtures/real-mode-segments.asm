bits 16
org 0

    mov esp, 0x800
    push cs
    pop gs
    xor ebx, ebx
    mov bx, gs
    mov dword [0x220], 0x12345678
    mov word [0x224], 0x0012
    lfs ecx, [0x220]
    mov edx, 0xfeedface
    mov [0x200], edx
    mov eax, [fs:0xe0]
    push dword 0x0034
    o32 pop fs
    o32 push fs
    pop edi
    mov word [0x228], 0xbeef
    mov word [0x22a], 0x0022
    les si, [0x228]
    xor ebp, ebp
    mov bp, es
    mov [0x204], ecx
    cmp eax, edx
    pause
    jmp 0xf000:0x0800

times 0x0800-($-$$) db 0
    hlt

times 0xfff0-($-$$) db 0
    jmp 0xf000:0

times 0x10000-($-$$) db 0
