bits 16
org 0

    mov edx, 0             ; Ignore the CPU model's reset signature in this arithmetic fixture.
    mov eax, 0x7fffffff
    add eax, 1
    mov bx, 0x0200
    mov [bx], eax
    stc
    mov cl, 0xff
    adc cl, 0
    mov [bx+4], cl
    sbb cl, 0x80
    mov [bx+5], cl
    or cx, 0x7f00
    and cx, 0xff80
    xor ah, cl
    test cx, ax
    cmp word [bx+4], cx
    stc
    mov si, 0x7fff
    inc si
    mov [bx+6], si
    jmp 0xf000:0x0800

times 0x0800-($-$$) db 0
    hlt

times 0xfff0-($-$$) db 0
    jmp 0xf000:0

times 0x10000-($-$$) db 0
