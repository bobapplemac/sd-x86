bits 16
org 0

    xor dx, dx
    mov sp, 0x9000
    o32 lgdt [cs:first_gdtr]
    o32 lidt [cs:first_idtr]
    sgdt [0x200]                  ; P6's 16-bit form stores a 24-bit base
    o32 sidt [0x300]
    mov ebx, [0x302]
    mov cx, [0x300]
    lgdt [cs:first_gdtr]          ; reload with the 24-bit base of 16-bit LGDT
    sgdt [0x300]
    mov esi, [0x302]
    mov ax, 0x000e
    lmsw ax
    smsw [0x206]
    mov ax, 1
    lmsw ax
    xor ax, ax
    lmsw ax                     ; attempted PE clear has no effect
    smsw ax
    mov ebp, cr0
    jmp finish

first_gdtr:
    dw 0x1324
    dd 0x34567890
first_idtr:
    dw 0x4567
    dd 0xabcde012

times 0x0800-($-$$) db 0
finish:
    hlt

times 0xfff0-($-$$) db 0
    jmp 0xf000:0

times 0x10000-($-$$) db 0
