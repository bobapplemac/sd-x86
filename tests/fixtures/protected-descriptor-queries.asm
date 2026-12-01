bits 16
org 0

    cli
    lgdt [cs:gdt_pointer]
    mov eax, cr0
    or eax, 1
    mov cr0, eax
    jmp dword 0x08:(0xf0000+protected_entry)

align 8
gdt:
    dq 0
    dq 0x00cf9b000000ffff           ; readable code
    dq 0x00cf93000000ffff           ; writable data
    dq 0x0040130000000abc           ; writable data, absent, byte-granular limit
    dq 0x0040910000000012           ; read-only data
gdt_end:
gdt_pointer:
    dw gdt_end-gdt-1
    dd 0xf0000+gdt

bits 32
protected_entry:
    mov ax, 0x10
    mov ds, ax
    xor esi, esi
    xor edi, edi
    mov bx, 0x18
    verr bx
    setz al
    mov [0x200], al
    verw bx
    setz al
    mov [0x201], al
    lar esi, bx
    lsl edi, bx
    mov bx, 0x20
    verr bx
    setz al
    mov [0x202], al
    verw bx
    setz al
    mov [0x203], al
    mov bx, 0x13
    verr bx
    setz al
    mov [0x204], al
    xor ebx, ebx
    mov ecx, 0x11223344
    lsl ecx, bx                    ; null selector leaves ECX intact
    setz al
    mov [0x205], al
    mov ebp, 0xaabbccdd
    mov word [0x210], 0x80
    lar ebp, [0x210]               ; selector beyond GDT limit
    setz al
    mov [0x206], al
    mov bx, 0x08
    verr bx
    setz al
    mov [0x207], al
    mov edx, 0
    cmp edi, 0xabc
    endbr32
    nop dword [edx+0x11223344]
    mov bx, 0x10
    mov dx, 3
    arpl bx, dx
    setz dl
    mov word [0x210], 0x12
    arpl word [0x210], bx
    mov dh, [0x210]
    arpl bx, bx
    setz ah
    jmp finish

times 0x0800-($-$$) db 0
finish:
    hlt

bits 16
times 0xfff0-($-$$) db 0
    jmp 0xf000:0

times 0x10000-($-$$) db 0
