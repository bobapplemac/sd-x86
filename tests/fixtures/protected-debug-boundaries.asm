bits 16
org 0

    cli
    lgdt [cs:gdtr]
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
gdtr:
    dw gdt_end-gdt-1
    dd 0xf0000+gdt
idtr:
    dw 15
    dd 0x5000

bits 32
protected_entry:
    mov ax, 0x10
    mov ds, ax
    mov ss, ax
    mov esp, 0x9000
    lidt [0xf0000+idtr]
    mov word [0x5008], debug_handler-$$
    mov word [0x500a], 0x08
    mov dword [0x500c], 0x000f8e00
    xor ebx, ebx
    xor edi, edi
    mov eax, 0xf0000+breakpoint
    mov dr0, eax
%ifdef CHECK_SS_SHADOW
    mov eax, 0xf0000+shadowed
    mov dr1, eax
    mov eax, 0x405                 ; enable both local instruction breakpoints
%else
    mov eax, 0x401
%endif
    mov esi, 0xf0000+after_step
    mov dr7, eax

breakpoint:
    inc ebx                        ; executes once, after the handler sets RF
    mov ax, 0x10
    push dword 0x102
    popfd
%ifdef CHECK_SS_SHADOW
    mov ss, ax                     ; suppress stepping here
%endif
shadowed:
    inc ebx                        ; skips DR1, takes TF trap after incrementing
after_step:
    jmp finish

debug_handler:
    inc edi
    mov edx, [esp]
    mov ecx, dr6
    test ecx, 0x4000
    jnz single_step
    mov [0x200], cl                ; DR6.B0, no single step
    mov [0x204], dl                ; return EIP is before INC
    mov ebp, [esp+8]               ; initial RF is clear
    or dword [esp+8], 0x10000
    iretd

single_step:
    shr ecx, 8
    mov [0x201], cl                ; DR6.BS in high byte
    mov [0x205], dl                ; return EIP is after INC
    and dword [esp+8], ~0x100
    iretd

times 0x0800-($-$$) db 0
finish:
    hlt

bits 16
times 0xfff0-($-$$) db 0
    jmp 0xf000:0

times 0x10000-($-$$) db 0
