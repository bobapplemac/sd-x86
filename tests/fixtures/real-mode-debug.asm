bits 16
org 0

    mov sp, 0x9000
    mov word [24], invalid_opcode
    mov word [26], 0xf000
    mov eax, dr6
    mov ebx, dr7
    mov ecx, 0x12345678
    mov dr0, ecx
    mov esi, dr0
    mov edx, dr4
    mov edi, dr5

    mov ebp, cr4
    or ebp, 8
    mov cr4, ebp
    mov edx, dr4                  ; now #UD, and EDX remains unchanged
    cmp esi, ecx
    jmp 0xf000:0x0800

invalid_opcode:
    push bp
    mov bp, sp
    add word [bp+2], 3
    mov byte [0x204], 6
    pop bp
    iret

times 0x0800-($-$$) db 0
    hlt

times 0xfff0-($-$$) db 0
    jmp 0xf000:0

times 0x10000-($-$$) db 0
