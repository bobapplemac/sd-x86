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
    dq 0x00cf9a000000ffff           ; ring 0 code
    dq 0x00cf92000000ffff           ; ring 0 data
    dq 0x00cffa000000ffff           ; ring 3 code
    dq 0x00cff2000000ffff           ; ring 3 data
    dq 0x0000890060000067           ; 32-bit TSS at 6000h
    dw handler-$$, 0x08
    db 2, 0xec                       ; DPL 3 call gate, two dword parameters
    dw 0x000f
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
    mov word [0x5180], finish-$$
    mov word [0x5182], 0x08
    mov dword [0x5184], 0x000fee00
    push dword 0x23
    push dword 0xa000
    push dword 2
    push dword 0x1b
    push dword 0xf0000+user_entry
    iretd

user_entry:
    push dword 0xacbd3020
    push dword 0x11223344
    call 0x33:0
    xor edx, edx
    mov dx, ds                     ; ring 0 DS was cleared by the return
    mov esi, esp                   ; both caller argument dwords were removed
    int 0x30

handler:
    mov ax, 0x10
    mov ds, ax
    mov eax, [esp+8]
    mov [0x200], eax
    mov eax, [esp+12]
    mov [0x204], eax
    mov ebp, [esp+4]                ; caller CS
    mov ebx, [esp+16]               ; caller's ESP before cleanup
    mov ecx, [esp+20]               ; caller SS
    mov edi, esp
    retf 8

times 0x0800-($-$$) db 0
finish:
    hlt

bits 16
times 0xfff0-($-$$) db 0
    jmp 0xf000:0

times 0x10000-($-$$) db 0
