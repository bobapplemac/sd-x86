bits 16
org 0

    cli
    lgdt [cs:gdt_pointer]
    mov eax, cr0
    or eax, 1
    mov cr0, eax
    jmp dword 0x10:(0xf0000+protected_entry)

align 8
gdt:
    dq 0, 0
    dq 0x00cf9a000000ffff
    dq 0x00cf92000000ffff
gdt_end:
gdt_pointer:
    dw gdt_end-gdt-1
    dd 0xf0000+gdt

bits 32
protected_entry:
    mov ax, 0x18
    mov ds, ax
    mov es, ax
    mov ss, ax
    mov esp, 0x9000

    mov dword [0x4000], 0x11111111
    mov dword [0x5000], 0x22222222
    mov dword [0x6000], 0x33333333
    mov dword [0x0810], 0xaaaaaaaa
    mov dword [0x1810], 0xbbbbbbbb
    mov dword [0x400810], 0x44444444
    mov dword [0x401810], 0x55555555

    mov dword [0x1000], 0x2003
    mov dword [0x1004], 0x3003
    mov dword [0x1008], 0x0083
    mov dword [0x2004], 0x1003
    mov dword [0x200c], 0x3003
    mov dword [0x23c0], 0x000f0003
    mov dword [0x3000], 0x4003
    mov eax, 0x1000
    mov cr3, eax
    mov eax, 0x10
    mov cr4, eax
    mov eax, cr0
    or eax, 0x80010000
    mov cr0, eax

    mov ebx, [0x400000]
    mov dword [0x3000], 0x5003
    invlpg [0x400000]
    mov esi, [0x400000]

    mov dword [0x3000], 0x6003
    mov eax, cr3
    mov cr3, eax
    mov edi, [0x400000]

    ; Prime different 4 KiB portions of the same 4 MiB translation.
    mov ecx, [0x800810]
    mov edx, [0x801810]
    mov dword [0x1008], 0x00400083
    invlpg [0x800810]
    mov ecx, [0x800810]
    mov edx, [0x801810]
    jmp finish

times 0x0800-($-$$) db 0
finish:
    hlt

bits 16
times 0xfff0-($-$$) db 0
    jmp 0xf000:0

times 0x10000-($-$$) db 0
