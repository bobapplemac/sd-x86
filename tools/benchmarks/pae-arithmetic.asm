bits 16
org 0

; The long form exercises paged MOV, arithmetic instructions and dword stores.
; Define WRITE_RMW to replace the loop's store with a read-modify-write.
; Define STACK_ACCESS to use a paged push/pop in place of the loop's load.
; Assemble with -DITERATIONS=16 for a final-state comparison through --rom.
%ifndef ITERATIONS
%define ITERATIONS 12000000
%endif

    cli
    lgdt [cs:gdt_pointer]
    mov eax, cr0
    or eax, 1
    mov cr0, eax
    jmp dword 0x10:(0xf0000+protected_entry)

align 8
gdt:
    dq 0, 0
    dq 0x00cf9a000000ffff
    dq 0x00cf92000000ffff
gdt_end:
gdt_pointer:
    dw gdt_end-gdt-1
    dd 0xf0000+gdt

bits 32
protected_entry:
    mov ax, 0x18
    mov ds, ax
    mov es, ax
    mov ss, ax
    mov esp, 0x9000
    mov dword [0x1000], 0x2001
    mov dword [0x2000], 0x3003
    mov dword [0x3780], 0x000f0003
    mov dword [0x3018], 0x4003
%ifdef STACK_ACCESS
    mov dword [0x3040], 0x8003
%endif
    mov dword [0x2010], 0x4003
    mov dword [0x2020], 0x0083
    mov dword [0x4000], 0x0003
    mov eax, 0x1000
    mov cr3, eax
    mov eax, 0x20
    mov cr4, eax
    mov eax, cr0
    or eax, 0x80010000
    mov cr0, eax

    mov ecx, ITERATIONS
    mov esi, 0x400200
    mov eax, 0x76543210
    mov [esi], eax
%ifdef ENABLE_IRQS
    sti                          ; Both PICs start masked.
%endif
.loop:
%ifdef STACK_ACCESS
    push eax
    pop ebx
%else
    mov ebx, [esi]
%endif
    mov edx, ebx
    imul edx, ebx
    shl edx, 1
    add eax, edx
    adc ebx, 3
%ifdef WRITE_RMW
    add [esi], eax
%else
    mov [esi], eax
%endif
    dec ecx
    jnz .loop
    jmp finish

times 0x0800-($-$$) db 0
finish:
    hlt

bits 16
times 0xfff0-($-$$) db 0
    jmp 0xf000:0

times 0x10000-($-$$) db 0
