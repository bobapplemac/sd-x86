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
    dq 0x0000890070000067          ; old TSS
    dq 0x0000890080000067          ; new TSS
gdt_end:
initial_gdt:
    dw gdt_end-gdt-1
    dd 0xf0000+gdt
ram_gdt:
    dw gdt_end-gdt-1
    dd 0x5000
idtr:
    dw 0x0e*8+7
    dd 0x6000

bits 32
protected_entry:
    mov ax, 0x10
    mov ds, ax
    mov es, ax
    mov ss, ax
    mov esp, 0xa000
    mov esi, 0xf0000+gdt
    mov edi, 0x5000
    mov ecx, (gdt_end-gdt)/4
    rep movsd
    lgdt [0xf0000+ram_gdt]
    lidt [0xf0000+idtr]
    mov ax, 0x18
    ltr ax
    mov word [0x6070], page_fault-$$
    mov word [0x6072], 8
    mov dword [0x6074], 0x000f8e00
%ifdef CHECK_TASK_TRAP
    mov word [0x6008], task_trap-$$
    mov word [0x600a], 8
    mov dword [0x600c], 0x000f8e00
    mov eax, 0x403                 ; local and global instruction breakpoint at linear 0
    mov dr7, eax
%endif

    mov dword [0x1000], 0x2003
    mov dword [0x3000], 0x4003
    mov ecx, 16
    xor ebx, ebx
    mov eax, 3
.map:
    mov [0x2000+ebx*4], eax
    mov [0x4000+ebx*4], eax
    inc ebx
    add eax, 0x1000
    loop .map
    mov dword [0x2020], 0          ; new TSS missing in the old task
    mov dword [0x2034], 0xb003
    mov dword [0x4034], 0xc003
    mov dword [0x23c0], 0xf0001
    mov dword [0x43c0], 0xf0001
    mov dword [0xb000], 0x11111111
    mov dword [0xc000], 0x22222222

    mov dword [0x701c], 0x1000     ; CR3 is a static field in each TSS
    mov dword [0x801c], 0x3000
    mov dword [0x8020], 0xf0000+new_task
    mov dword [0x8024], 2
    mov dword [0x8038], 0xb000
    mov word [0x8048], 0x10
    mov word [0x804c], 8
    mov word [0x8050], 0x10
    mov word [0x8054], 0x10
%ifdef CHECK_TASK_TRAP
    mov byte [0x8064], 1          ; trap before the first instruction in the incoming task
%endif
    mov eax, 0x1000
    mov cr3, eax
    mov eax, cr0
    or eax, 0x80010000
    mov cr0, eax
    call 0x20:0                    ; #PF on the incoming TSS, then retry
    mov eax, cr3
    mov ebx, [0xd000]
    mov edx, [0x208]               ; error code
%ifdef CHECK_TASK_TRAP
    or edx, [0x218]                ; DR6.BT, saved EIP check and DR7 low enable bits
%endif
    mov ecx, [0x20c]               ; TR at the fault
    mov esi, [0x210]               ; CR3 at the fault
    mov edi, [0x214]               ; CR3 in the inner task
    movzx ebp, byte [0x5025]       ; target is available after nested IRET
    cmp eax, 0x1000
    jmp finish

page_fault:
    mov eax, cr2
    and eax, 0xfffff000
    mov [0x204], eax
    mov eax, [esp]
    mov [0x208], eax
    str ax
    mov [0x20c], ax
    mov eax, cr3
    mov [0x210], eax
    mov dword [0x2020], 0x8003
    invlpg [0x8000]
    add esp, 4
    iretd

%ifdef CHECK_TASK_TRAP
task_trap:
    mov eax, dr6
    and eax, 0x8000
    cmp dword [esp], 0xf0000+new_task
    jne .wrong_address
    or eax, 0x10000
.wrong_address:
    mov ebx, dr7
    and ebx, 3
    or eax, ebx
    mov [0x218], eax
    iretd
%endif

new_task:
    mov eax, cr3
    mov [0x214], eax
    mov eax, [0xd000]
    mov [0x200], eax
    iretd

times 0x0800-($-$$) db 0
finish:
    hlt

bits 16
times 0xfff0-($-$$) db 0
    jmp 0xf000:0

times 0x10000-($-$$) db 0
