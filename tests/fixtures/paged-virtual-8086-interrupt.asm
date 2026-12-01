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

%macro gate 3
    mov word [0x5000+8*%1], %2-$$
    mov word [0x5002+8*%1], 8
    mov dword [0x5004+8*%1], %3
%endmacro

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
    gate 0x0e, page_fault, 0x000f8e00
    gate 0x20, timer, 0x000f8e00
    gate 0x30, exit_guest, 0x000fee00

    mov dword [0x1000], 0x2007
    mov dword [0x2000], 0x0003     ; output is supervisor only
    mov dword [0x200c], 0x3007     ; VM86 DS
    mov dword [0x2010], 0x4003
    mov dword [0x2014], 0x5003
    mov dword [0x2018], 0x6003
    mov dword [0x2020], 0x8003     ; ring 0 stack
    mov dword [0x2024], 0x9007     ; VM86 stack
    mov dword [0x23c0], 0xf0007
    mov eax, 0x1000
    mov cr3, eax
    mov eax, cr0
    or eax, 0x80010000
    mov cr0, eax

    mov al, 0x11
    out 0x20, al
    mov al, 0x20
    out 0x21, al
    mov al, 4
    out 0x21, al
    mov al, 1
    out 0x21, al
    mov al, 0x30                  ; PIT channel 0, mode 0
    out 0x43, al
    mov al, 64
    out 0x40, al
    xor al, al
    out 0x40, al
    mov al, 0xfe
    out 0x21, al

    push dword 0x700
    push dword 0x500
    push dword 0x300
    push dword 0
    push dword 0x900
    push dword 0xabcd0800
    push dword 0x23202            ; VM, IOPL 3, IF
    push dword 0xf000
    push dword user_entry
    iretd

bits 16
user_entry:
    mov byte [0x200], 0x5a
    mov al, [es:0x200]            ; VM86 reads with CPL 3 page permissions
after_fault:
    cmp byte [0x201], 0
    je after_fault
    mov al, [0x200]
    mov [0x202], al
    int 0x30                      ; return only after the IRQ

bits 32
page_fault:
    mov eax, cr2
    mov [ss:0x200], ax
    mov al, [esp]
    mov [ss:0x202], al
    mov dword [esp+4], after_fault
    add esp, 4
    iretd

timer:
    mov ax, ds                    ; VM86 exit clears data selectors
    mov [ss:0x204], ax
    mov ax, [esp+4]               ; VM86 CS
    mov [ss:0x206], ax
    mov byte [ss:0x3201], 1
    mov al, 0x20
    out 0x20, al
    iretd

exit_guest:
    mov bl, [ss:0x3202]
    mov ecx, [esp+12]             ; full VM86 ESP restored across captures
    mov edx, [esp+16]
    mov ebp, [esp+24]             ; VM86 DS
    mov esi, [esp+28]
    mov edi, [esp+32]
    mov byte [ss:0x203], 1
    jmp finish

times 0x0800-($-$$) db 0
finish:
    hlt

bits 16
times 0xfff0-($-$$) db 0
    jmp 0xf000:0

times 0x10000-($-$$) db 0
