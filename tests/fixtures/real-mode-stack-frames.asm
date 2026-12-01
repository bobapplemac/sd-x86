bits 16
org 0

    mov sp, 0x9000
    mov bp, 0x9100
    mov word [0x90fe], 0xf521
    enter 0x10, 2
    mov [0x200], bp
    mov bx, sp
    mov [0x202], bx
    mov ax, [bp-2]
    mov [0x204], ax
    leave
    xor dx, dx
    mov cx, 0x4a34
    mov bx, 0x1a70
    mov si, 0x0223
    mov di, 0x398a
    pusha
    xor cx, cx
    xor bx, bx
    xor si, si
    xor di, di
    popa
    mov word [0x14], bound_fault
    mov word [0x16], 0xf000
    mov word [0x300], -5
    mov word [0x302], 12
    mov ax, -5
    bound ax, [0x300]
    mov ax, 13
    bound ax, [0x300]
after_bound:
    mov bp, 0x9100
    cmp ax, ax
    jmp finish
bound_fault:
    mov bp, sp
    mov word [bp], after_bound
    inc word [0x206]
    iret

times 0x0800-($-$$) db 0
finish:
    hlt

times 0xfff0-($-$$) db 0
    jmp 0xf000:0

times 0x10000-($-$$) db 0
