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
    dq 0x00008900600000e8           ; TSS and two map bytes for COM1 scratch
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
    mov word [0x6066], 0x68
    mov word [0x60e7], 0x017f      ; allow 3ffh, deny 400h
    mov word [0x5068], fault-$$
    mov word [0x506a], 0x08
    mov dword [0x506c], 0x000f8e00
    mov word [0x5180], finish-$$
    mov word [0x5182], 0x08
    mov dword [0x5184], 0x000fee00
    mov eax, cr4
    or eax, 4
    mov cr4, eax                   ; restrict RDTSC to ring 0
    xor ebx, ebx
    xor ebp, ebp
    push dword 0x23
    push dword 0xa000
    push dword 2
    push dword 0x1b
    push dword 0xf0000+user_entry
    iretd

user_entry:
    mov ax, 0x23
    mov ds, ax
    mov dx, 0x3ff
    mov eax, 0x5a
    out dx, al
    in al, dx
    mov [0x200], eax
    out dx, ax                    ; denied by the second bitmap byte
    in ax, dx                     ; same permission check for reads
    cli
    sti
    rdtsc
    mov ecx, -1
    rdpmc
    mov [0x204], ebx
    int 0x30

fault:
    or ebp, [esp]                 ; all six error codes must be zero
    inc ebx
    inc dword [esp+4]
    cmp ebx, 2
    jbe skip_second_byte           ; operand override and port opcode
    cmp ebx, 5
    jb return
skip_second_byte:
    inc dword [esp+4]
return:
    add esp, 4
    iretd

times 0x0800-($-$$) db 0
finish:
    hlt

bits 16
times 0xfff0-($-$$) db 0
    jmp 0xf000:0

times 0x10000-($-$$) db 0
