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
    dq 0x00cf9b000000ffff
    dq 0x00cf93000000ffff
gdt_end:
gdt_pointer:
    dw gdt_end-gdt-1
    dd 0xf0000+gdt
idtr:
    dw 14*8+7
    dd 0x5000

bits 32
protected_entry:
    mov ax, 0x10
    mov ds, ax
    mov ss, ax
    mov esp, 0x9000
    lidt [0xf0000+idtr]
    mov word [0x5070], fault_handler-$$
    mov word [0x5072], 0x08
    mov dword [0x5074], 0x000f8e00
    mov dword [0x1000], 0x2003
    mov dword [0x2000], 3
    mov dword [0x2008], 0x2003
    mov dword [0x2014], 0x5003
    mov dword [0x2020], 0x8003
    mov dword [0x23c0], 0xf0003
    mov eax, 0x1000
    mov cr3, eax
    mov eax, cr0
    or eax, 0x80000000
    mov cr0, eax

faulting_instruction:
    lock inc dword [0x3000]       ; fault must describe a write before reading the operand
    mov edi, [0x3000]
    jmp finish

fault_handler:
    mov ebx, cr2
    mov ecx, [esp]                 ; present=0, write=1, user=0
    mov edx, [esp+4]               ; address of the instruction to restart
    mov esi, [esp+12]              ; saved EFLAGS
    mov [0x200], ebx
    mov [0x204], ecx
    mov dword [0x200c], 0x3003      ; make the destination present
    add esp, 4
    iretd

times 0x0800-($-$$) db 0
finish:
    hlt

bits 16
times 0xfff0-($-$$) db 0
    jmp 0xf000:0

times 0x10000-($-$$) db 0
