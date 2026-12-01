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
    mov word [0x5008], debug_handler-$$
    mov word [0x500a], 0x08
    mov dword [0x500c], 0x000f8e00
    mov word [0x5068], protection_handler-$$
    mov word [0x506a], 0x08
    mov dword [0x506c], 0x000f8e00
    mov eax, 0x0000000f
    mov dr6, eax
    mov word [0x5180], handler-$$
    mov word [0x5182], 0x08
    mov dword [0x5184], 0x000fee00
    mov dword [0x1000], 0x2007
    mov dword [0x2000], 0x0003       ; output is supervisor only
    mov dword [0x2010], 0x4003       ; GDT, IDT, TSS are supervisor only
    mov dword [0x2014], 0x5003
    mov dword [0x2018], 0x6003
    mov dword [0x2020], 0x8003       ; ring 0 stack
    mov dword [0x2024], 0x9007       ; ring 3 stack
    mov dword [0x23c0], 0xf0007
    mov eax, 0x1000
    mov cr3, eax
    mov eax, cr0
    or eax, 0x80000000
    mov cr0, eax
    push dword 0x23
    push dword 0xa000
    push dword 2
    push dword 0x1b
    push dword 0xf0000+user_entry
    iretd

user_entry:
    mov esi, 0
    mov si, ds                      ; kernel data selector has become null
    mov ax, 0x23
    mov ds, ax                      ; supervisor GDT access here sets accessed
%ifdef CHECK_INT1
    db 0xf1                         ; #DB through a DPL 0 gate
%endif
after_int1:
    db 0xcd, 1                      ; #GP through the same gate
after_int_n:
    mov ebx, 1
    int 0x30
    mov edx, esp                    ; user stack pointer was restored
    mov ebx, 2
    int 0x30

handler:
    cmp ebx, 1
    jne finish
    mov ebp, [esp+4]                ; saved user CS
    mov ecx, [esp+16]               ; saved user SS
    mov edi, [esp+12]               ; saved user ESP
    mov [ss:0x200], bp
    mov [ss:0x202], cx
    iretd

debug_handler:
    mov eax, dr6
    and eax, 0xf
    mov [ss:0x204], al
    cmp dword [esp], 0xf0000+after_int1
    sete byte [ss:0x205]
    iretd

protection_handler:
    mov eax, [esp]
    mov [ss:0x206], al
    cmp dword [esp+4], 0xf0000+after_int1
    sete byte [ss:0x207]
    mov dword [esp+4], 0xf0000+after_int_n
    add esp, 4
    iretd

times 0x0800-($-$$) db 0
finish:
    hlt

bits 16
times 0xfff0-($-$$) db 0
    jmp 0xf000:0

times 0x10000-($-$$) db 0
