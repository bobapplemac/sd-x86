bits 16
org 0

    mov dword [0x200], 0x01020304
    mov dword [0x204], 0x55667788
    mov al, 4
    mov bl, 5
    lock cmpxchg [0x200], bl

    mov eax, 0x01020305
    mov edx, 0x55667788
    mov ebx, 0xaabbccdd
    mov ecx, 0x11223344
    lock cmpxchg8b [0x200]
    mov eax, 0
    lock cmpxchg8b [0x200]

    mov si, 1
    lock xadd [0x200], si
    mov cx, 8
    mov di, 0x200
    mov al, 0x33
    repne scasb
    jmp 0xf000:0x0800

times 0x0800-($-$$) db 0
    hlt

times 0xfff0-($-$$) db 0
    jmp 0xf000:0

times 0x10000-($-$$) db 0
