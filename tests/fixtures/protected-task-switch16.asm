bits 16
org 0

    cli
    lgdt [cs:initial_gdt]
    mov eax, cr0
    or eax, 1
    mov cr0, eax
    jmp dword 0x08:(0xf0000+protected_entry)

align 8
gdt:
    dq 0
    dq 0x00cf9b000000ffff
    dq 0x00cf93000000ffff
    dq 0x0000890060000067          ; task A, 32-bit TSS at 6000h
    dq 0x000081006100002b          ; task B, 16-bit TSS at 6100h
    dq 0x00009b0f0000ffff          ; 16-bit code based at F0000h
gdt_end:
initial_gdt:
    dw gdt_end-gdt-1
    dd 0xf0000+gdt
ram_gdt:
    dw gdt_end-gdt-1
    dd 0x4000

bits 32
protected_entry:
    mov ax, 0x10
    mov ds, ax
    mov es, ax
    mov ss, ax
    mov esp, 0x9000
    mov esi, 0xf0000+gdt
    mov edi, 0x4000
    mov ecx, (gdt_end-gdt)/4
    rep movsd
    lgdt [0xf0000+ram_gdt]
    mov ax, 0x18
    ltr ax
    mov word [0x610e], child
    mov word [0x6110], 2
    mov word [0x6112], 0xb321
    mov word [0x611a], 0xa000
    mov word [0x6122], 0x10
    mov word [0x6124], 0x28
    mov word [0x6126], 0x10
    mov word [0x6128], 0x10
    mov ebx, 0x221144e1
    call 0x20:0
    mov [0x204], bl
    mov dl, [0x4025]
    mov [0x205], dl
    mov al, [0x6100]
    mov [0x206], al
    jmp finish

bits 16
child:
    mov [0x200], ax
    pushf
    pop ax
    mov [0x202], ax
    iret

bits 32
times 0x0800-($-$$) db 0
finish:
    hlt

bits 16
times 0xfff0-($-$$) db 0
    jmp 0xf000:0

times 0x10000-($-$$) db 0
