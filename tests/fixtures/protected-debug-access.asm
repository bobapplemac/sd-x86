bits 16
org 0

    cli
    lgdt [cs:gdtr]
    mov eax, cr0
    or eax, 1
    mov cr0, eax
    jmp dword 0x08:(0xf0000+protected_entry)

align 8
gdt:
    dq 0
    dq 0x00cf9b000000ffff
    dq 0x00cf93000000ffff
gdt_end:
gdtr:
    dw gdt_end-gdt-1
    dd 0xf0000+gdt
idtr:
    dw 15
    dd 0x5000

bits 32
protected_entry:
    mov ax, 0x10
    mov ds, ax
    mov ss, ax
    mov esp, 0x9000
    lidt [0xf0000+idtr]
    mov word [0x5008], debug_handler-$$
    mov word [0x500a], 0x08
    mov dword [0x500c], 0x000f8e00
    xor edi, edi
    xor ebx, ebx
    xor edx, edx
    mov eax, 0x300
    mov dr0, eax
    mov eax, 0x304
    mov dr1, eax
    mov eax, 0x00350405            ; DR0 two-byte write, DR1 one-byte read/write
    mov dr7, eax
    mov al, [0x301]                ; write-only DR0 ignores this read
    mov byte [0x301], 0x65         ; matches DR0's second byte
after_write:
    movzx esi, byte [0x301]
    movzx ebp, byte [0x304]        ; matches DR1
after_read:
    mov eax, cr4
    or eax, 8
    mov cr4, eax
    mov eax, 0x80
    mov dr2, eax
    mov eax, 0x02350415            ; enable DR2 for I/O
    mov dr7, eax
    mov al, 0x44
    out 0x80, al
    jmp finish

debug_handler:
    mov ecx, dr6
    and ecx, 0xf
    or ebx, ecx
    mov ecx, [esp]
    mov [0x200+edi], cl
    inc edi
    iretd

times 0x0800-($-$$) db 0
finish:
    hlt

bits 16
times 0xfff0-($-$$) db 0
    jmp 0xf000:0

times 0x10000-($-$$) db 0
