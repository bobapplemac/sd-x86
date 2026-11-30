bits 16
org 0

    cli
    lgdt [cs:gdt_pointer]
    mov eax, cr0
    or eax, 0x2b                    ; PE, MP, TS, NE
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
    dw 16*8+7
    dd 0x5000
control: dw 0x037e

bits 32
protected_entry:
    mov ax, 0x10
    mov ds, ax
    mov ss, ax
    mov esp, 0x9000
    lidt [0xf0000+idtr]
    mov word [0x5038], nm_handler-$$
    mov word [0x503a], 0x08
    mov dword [0x503c], 0x000f8e00
    mov word [0x5080], mf_handler-$$
    mov word [0x5082], 0x08
    mov dword [0x5084], 0x000f8e00
    mov ebx, 0
    fninit                         ; #NM, CLTS in handler, then restart
    fldcw [0xf0000+control]
    fldz
    fldz
    fdiv st0, st1                  ; unmasked invalid records a pending fault
    fwait                          ; #MF, FNCLEX in handler, then restart
    fnstsw ax
    mov dx, ax
    mov ecx, cr0
    cmp ebx, 2
    jmp finish

nm_handler:
    inc ebx
    mov eax, [esp]
    mov [0x200], eax
    clts
    iretd

mf_handler:
    inc ebx
    mov eax, [esp]
    mov [0x204], eax
    fnclex
    iretd

times 0x0800-($-$$) db 0
finish:
    hlt

bits 16
times 0xfff0-($-$$) db 0
    jmp 0xf000:0

times 0x10000-($-$$) db 0
