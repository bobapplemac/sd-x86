bits 16
org 0

    cli
    cld
    mov esp, 0x9000
    mov ax, 0x2000
    mov es, ax
    xor edi, edi
    xor edx, edx
    mov word [8 * 4], timer_irq
    mov word [8 * 4 + 2], 0xf000
    mov al, 0x11
    out 0x20, al
    mov al, 8
    out 0x21, al
    mov al, 4
    out 0x21, al
    mov al, 1
    out 0x21, al
    mov al, 0xfe
    out 0x21, al
    mov al, 0x30
    out 0x43, al
    mov ax, 24
    out 0x40, al
    mov al, ah
    out 0x40, al
    mov al, 0x5a
    mov ecx, 65536
    sti
string_start:
    a32 rep stosb
    cli
    mov al, [es:0]
    mov [0x204], al
    mov al, [es:0xffff]
    mov [0x205], al
    jmp finish

timer_irq:
    push ax
    push ebx
    mov bx, sp
    cmp word [ss:bx+6], string_start
    sete byte [0x200]             ; saved IP points to the full REP instruction
    cmp ecx, 65536
    setb byte [0x201]             ; at least one iteration retired
    test ecx, ecx
    setnz byte [0x202]            ; some iterations remain
    mov ebx, ecx
    add ebx, edi
    cmp ebx, 65536
    sete byte [0x203]             ; exactly one increment for each decrement
    mov al, 0x20
    out 0x20, al
    pop ebx
    pop ax
    iret

times 0x0800-($-$$) db 0
finish:
    hlt

times 0xfff0-($-$$) db 0
    jmp 0xf000:0

times 0x10000-($-$$) db 0
