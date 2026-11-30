bits 16
org 0

    mov edx, 0
    mov esp, 0x0800
    mov si, 0x0200
    mov di, 0x0204
    mov ax, 0x1634
    mov bx, 0xabcd
    mov [si], ax
    mov [si+2], bx
    mov cx, 2
    cld
    rep movsw
    call calculate
    cmp ax, 0x040e
    jne unexpected
    stc
    jmp 0xf000:0x0800

calculate:
    push bp
    mov bp, sp
    lea ax, [si+3]
    shl ax, 1
    pushf
    pop bx
    and bx, 0xffeF         ; AF is undefined after SHL.
    leave
    ret

unexpected:
    hlt

times 0x0800-($-$$) db 0
    hlt

times 0xfff0-($-$$) db 0
    jmp 0xf000:0

times 0x10000-($-$$) db 0
