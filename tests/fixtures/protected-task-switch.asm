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
    dq 0x0000890060000067         ; task A at 6000h
    dq 0x0000890061000067         ; task B at 6100h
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
    mov dword [0x5068], 0x00200000
    mov dword [0x506c], 0x00008500  ; #GP also points to task B
    mov dword [0x5180], 0x00200000
    mov dword [0x5184], 0x00008500  ; vector 30 points to task B
    mov dword [0x6120], 0xf0000+called
    mov dword [0x6124], 2
    mov dword [0x6134], 0x112233a4  ; incoming EBX
    mov dword [0x6138], 0xa000     ; incoming ESP
    mov dword [0x6148], 0x10
    mov dword [0x614c], 0x08
    mov dword [0x6150], 0x10
    mov dword [0x6154], 0x10
    mov ebx, 0xcafebabe
    call 0x20:0
    mov byte [0x202], bl           ; task A's register was restored
    mov al, [0x4025]
    mov byte [0x203], al           ; task B available after IRET
    int 0x30
    mov ax, 0x80
    mov ds, ax                    ; invalid selector produces #GP(80h)
    jmp 0x20:0

called:
    mov byte [0x200], bl
    mov al, [0x6100]
    mov byte [0x201], al           ; task A backlink
    iretd

interrupted:
    mov byte [0x204], 0x61
    iretd

faulted:
    pop eax
    mov byte [0x205], al           ; error code pushed onto the new task's stack
    mov esi, [0x6020]              ; faulting EIP saved in task A
    add dword [0x6020], 2          ; resume after the faulting MOV DS
    pushfd
    pop edi
    iretd

jumped:
    mov al, [0x401d]
    mov byte [0x206], al           ; task A available after JMP
    mov al, [0x4025]
    mov byte [0x207], al           ; task B busy
    str dx
    mov ecx, cr0                   ; TS set
    pushfd
    pop ebp                        ; NT clear after non-nested JMP
    jmp finish

times 0x0800-($-$$) db 0
finish:
    hlt

bits 16
times 0xfff0-($-$$) db 0
    jmp 0xf000:0

times 0x10000-($-$$) db 0
