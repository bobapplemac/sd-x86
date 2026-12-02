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

    ; Load the second group of tests from LBA 2, past the data marker at LBA 1.
    mov word [si+2], 1
    mov word [si+4], edd_checks
    mov dword [si+8], 2
    mov ax, 0x4200
    int 0x13
    jc failure
    jmp edd_checks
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
times 2 * 512 - ($ - $$) db 0
edd_checks:
    inc bp
    mov si, 0x500
    mov word [si], 0x1e
    mov ah, 0x48
    int 0x13
    jc failure
    cmp word [si], 0x1e
    jne failure
    cmp dword [si+26], -1
    jne failure
    test word [si+2], 8          ; No write-with-verify capability.
    jnz failure

    inc bp
    mov si, packet
    mov word [si+2], 2
    mov word [si+4], 0x500
    mov dword [si+8], 6
    mov dword [0x500], 0x12345678
    mov dword [0x700], 0x87654321
    mov ax, 0x4302
    int 0x13
    jnc failure
    cmp ah, 1
    jne failure
    mov ax, 0x4301
    int 0x13
    jc failure
    cmp word [si+2], 2
    jne failure

    inc bp
    mov dword [si+4], -1         ; Verify and seek require no guest data buffer.
    mov ah, 0x44
    int 0x13
    jc failure
    cmp word [si+2], 2
    jne failure
    mov ah, 0x47
    int 0x13
    jc failure
    mov dword [si+8], 8
    mov ah, 0x47
    int 0x13
    jnc failure
    cmp ah, 4
    jne failure

    inc bp
    mov word [si+4], 0x900
    mov word [si+6], 0
    mov dword [si+8], 6
    mov ah, 0x42
    int 0x13
    jc failure
    cmp word [si+2], 2
    jne failure
    cmp dword [0x900], 0x12345678
    jne failure
    cmp dword [0xb00], 0x87654321
    jne failure
%ifdef EDD_PARTIAL_READ
    ; The managed disk fails its third read of LBA 7, after verify and read-back.
    inc bp
    mov dword [0x900], 0
    mov dword [0xb00], 0x55aa55aa
    mov ah, 0x42
    int 0x13
    jnc failure
    cmp ah, 0x20
    jne failure
    cmp word [si+2], 1
    jne failure
    cmp dword [0x900], 0x12345678
    jne failure
    cmp dword [0xb00], 0x55aa55aa
    jne failure
    mov si, partial_passed
    jmp report
partial_passed: db "PASS BIOS partial EDD read", 13, 10, 0
%else
    mov si, passed
    jmp report
%endif

times 3 * 512 - ($ - $$) db 0
times 8 * 512 - ($ - $$) db 0
