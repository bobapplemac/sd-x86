bits 16
org 0

scratch equ 0x00810000
scratch_bytes equ 65536
result equ 0x00800200
%ifdef WRITE_DWORDS
    element_bytes equ 4
%else
    element_bytes equ 1
%endif

    cli
    lgdt [cs:gdt_pointer]
    mov eax, cr0
    or eax, 1
    mov cr0, eax
    jmp dword 0x10:(0xf0000 + protected_entry)

align 8
gdt:
    dq 0, 0
    dq 0x00cf9a000000ffff
    dq 0x00cf92000000ffff
gdt_end:
gdt_pointer:
    dw gdt_end - gdt - 1
    dd 0xf0000 + gdt

bits 32
protected_entry:
    mov ax, 0x18
    mov ds, ax
    mov es, ax
    mov ss, ax
    mov dword [0x1000], 0x2001    ; PDPTE for the low address space.
    mov dword [0x2000], 0x3003    ; Page table for the executing ROM.
    mov dword [0x3780], 0xf0003   ; Identity-map linear 0xf0000.
    mov dword [0x2020], 0x0083    ; Map 0x800000 to physical 0 with a 2 MiB page.
    mov eax, 0x1000
    mov cr3, eax
    mov eax, 0x20
    mov cr4, eax
    mov eax, cr0
    or eax, 0x80010000
    mov cr0, eax

    cld
    xor eax, eax
    mov edx, 16384
.fill:
    inc eax
    mov edi, scratch
    mov ecx, scratch_bytes / element_bytes
%ifdef WRITE_DWORDS
    rep stosd
    cmp [scratch], eax
    jne .failed
    cmp [scratch + scratch_bytes - 4], eax
%else
    rep stosb
    cmp [scratch], al
    jne .failed
    cmp [scratch + scratch_bytes - 1], al
%endif
    jne .failed
    mov [result], eax
    dec edx
    jnz .fill
    hlt
.failed:
    mov dword [result], 0xffffffff
    hlt

bits 16
times 0xfff0 - ($ - $$) db 0
    jmp 0xf000:0
times 0x10000 - ($ - $$) db 0
