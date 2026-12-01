bits 16
org 0x7c00

    cli
    xor ax, ax
    mov ds, ax
    mov es, ax
    cld
    mov bp, 1
    cmp dl, 0x80
    jne failure
    int 0x12
    cmp ax, 639
    jne failure

    inc bp
    xor ebx, ebx
    mov di, 0x500
    call e820
    cmp dword [es:di], 0
    jne failure
    cmp dword [es:di+8], 0x9fc00
    jne failure
    cmp dword [es:di+16], 1
    jne failure
    call e820
    cmp dword [es:di], 0x9fc00
    jne failure
    cmp dword [es:di+16], 2
    jne failure
    call e820
    cmp dword [es:di], 0x100000
    jne failure
    cmp dword [es:di+8], 47 * 1024 * 1024 ; fixture runs with 48 MiB
    jne failure
    cmp dword [es:di+16], 1
    jne failure
    call e820
    cmp dword [es:di], 0xffff0000
    jne failure
    test ebx, ebx
    jnz failure

    inc bp
    mov dl, 0x80
    mov bx, 0x55aa
    mov ah, 0x41
    int 0x13
    jc failure
    cmp bx, 0xaa55
    jne failure
    test cx, 1
    jz failure
    mov si, 0x500
    mov word [si], 0x1a
    mov ah, 0x48
    int 0x13
    jc failure
    cmp dword [si+16], 8
    jne failure
    cmp word [si+24], 512
    jne failure

    inc bp
    mov ax, 0x0201
    mov bx, 0x500
    mov cx, 2
    mov dx, 0x0080
    std                            ; disk service restores caller direction
    int 0x13
    jc failure
    cmp ax, 1
    jne failure
    pushf
    pop ax
    test ax, 0x400
    jz failure
    cld
    cmp dword [0x500], 0x414f4950
    jne failure

    inc bp
    mov si, packet
    mov ax, 0x4200
    int 0x13
    jnc failure
    cmp ah, 9
    jne failure
    cmp word [si+2], 0
    jne failure
    mov word [si+2], 1
    mov word [si+4], 0x600
    mov ax, 0x4200
    int 0x13
    jc failure
    cmp word [si+2], 1
    jne failure
    cmp dword [0x600], 0x414f4950
    jne failure

    mov si, passed
    jmp report
failure:
    cld
    mov ax, bp
    add al, '0'
    mov [failed_case], al
    mov si, failed
report:
    lodsb
    test al, al
    jz .halt
    mov ah, 0x0e
    int 0x10
    jmp report
.halt:
    cli
    hlt
    jmp .halt

e820:
    mov eax, 0xe820
    mov edx, 0x534d4150
    mov ecx, 24
    int 0x15
    jc failure
    cmp eax, 0x534d4150
    jne failure
    cmp ecx, 24
    jne failure
    cmp dword [es:di+20], 1
    jne failure
    ret

packet:
    dw 0x10, 1, 0xff00, 0
    dq 1
passed: db "PASS BIOS services", 13, 10, 0
failed: db "FAIL BIOS service "
failed_case: db '?', 13, 10, 0

times 510 - ($ - $$) db 0
dw 0xaa55
dd 0x414f4950
times 8 * 512 - ($ - $$) db 0
