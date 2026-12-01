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
    mov ax, 0x18
    ltr ax
    mov dword [0x6004], 0x9000
    mov word [0x6008], 0x10
    mov word [0x5068], fault-$$
    mov word [0x506a], 0x08
    mov dword [0x506c], 0x000f8e00
    mov word [0x5180], success-$$
    mov word [0x5182], 0x08
    mov dword [0x5184], 0x000fee00
    push dword 0x400
    push dword 0x500
    push dword 0x3000
    push dword 0x600
    push dword 0x900
    push dword 0xabcd0100
    push dword 0x20002             ; VM, IOPL 0
    push dword 0xf000
    push dword user_entry
    iretd

bits 16
user_entry:
    mov word [0x200], 0x169a
    cli                            ; #GP(0), monitor raises IOPL
    pushf
    pop ax
    xor ebx, ebx
    mov bx, ax
    mov ax, 0x700
    mov es, ax
    pushf
    push cs
    push word in_virtual_mode
    iret                           ; 16-bit local return
in_virtual_mode:
    mov word [es:0x100], 0x52a7
    int 0x30

bits 32
fault:
    xor eax, eax
    mov ax, ds                     ; cleared on VM86 exit
    or eax, [esp]                  ; error code zero
    mov [ss:0x204], eax
    inc dword [esp+4]
    or dword [esp+12], 0x3000
    add esp, 4
    iretd

success:
    xor eax, eax
    mov ax, ds
    mov [ss:0x206], ax
    mov ds, word [ss:kernel_data_address]
    mov ax, [0x30200]
    mov [0x200], ax
    mov ax, [0x7100]
    mov [0x202], ax
    mov ecx, [esp+12]              ; full previous ESP
    mov edx, [esp+16]              ; previous SS
    mov ebp, [esp+20]              ; new ES
    mov esi, [esp+28]              ; restored FS
    mov edi, [esp+32]              ; restored GS
    jmp finish

kernel_data_address equ 0xf0000 + kernel_data
kernel_data:
    dw 0x10

times 0x0800-($-$$) db 0
finish:
    hlt

bits 16
times 0xfff0-($-$$) db 0
    jmp 0xf000:0

times 0x10000-($-$$) db 0
