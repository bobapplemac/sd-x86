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
    dq 0x00cf9a000000ffff
    dq 0x00cf92000000ffff
    dq 0x00cffa000000ffff
    dq 0x00cff2000000ffff
    dq 0x0000890060000067
gdt_end:
initial_gdt:
    dw gdt_end-gdt-1
    dd 0xf0000+gdt
ram_gdt:
    dw gdt_end-gdt-1
    dd 0x4000
idtr:
    dw 0x30*8+7
    dd 0x5000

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
    lidt [0xf0000+idtr]
    mov ax, 0x28
    ltr ax
    mov dword [0x6004], 0x9000
    mov word [0x6008], 0x10
    mov word [0x5070], page_fault-$$
    mov word [0x5072], 0x08
    mov dword [0x5074], 0x000f8e00
    mov word [0x5088], alignment_fault-$$
    mov word [0x508a], 0x08
    mov dword [0x508c], 0x000f8e00
    mov word [0x5180], finish-$$
    mov word [0x5182], 0x08
    mov dword [0x5184], 0x000fee00
    mov dword [0x1000], 0x2007
    mov dword [0x2000], 0x0007
    mov dword [0x200c], 0x7007      ; user mapping adjacent to supervisor GDT
    mov dword [0x2010], 0x4003
    mov dword [0x2014], 0x5003
    mov dword [0x2018], 0x6003
    mov dword [0x2020], 0x8003
    mov dword [0x2024], 0x9007
    mov dword [0x23c0], 0xf0007
    mov eax, 0x1000
    mov cr3, eax
    mov eax, cr0
    or eax, 0x80040000            ; PG and AM
    mov cr0, eax
    xor ebp, ebp
    xor ebx, ebx
    xor edx, edx
    push dword 0x23
    push dword 0xa000
    push dword 0x40002            ; AC
    push dword 0x1b
    push dword 0xf0000+user_entry
    iretd

user_entry:
    mov ax, 0x23
    mov ds, ax
    mov eax, 0x12345678
%ifdef CHECK_ALIGNMENT
    mov [0x201], eax              ; #AC(0) before any store
%endif
after_store:
    mov edx, [0x3ffe]             ; #PF(5) wins over #AC
after_load:
    int 0x30

alignment_fault:
    pop ebp
    mov byte [ss:0x204], 1
    mov dword [esp], 0xf0000+after_store
    iretd

page_fault:
    pop ebx
    mov edx, cr2
    mov dword [esp], 0xf0000+after_load
    iretd

times 0x0800-($-$$) db 0
finish:
    hlt

bits 16
times 0xfff0-($-$$) db 0
    jmp 0xf000:0

times 0x10000-($-$$) db 0
