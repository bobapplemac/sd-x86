bits 16
org 0

%macro nic_out 2
    mov dx, 0x300 + %1
    mov al, %2
    out dx, al
%endmacro

    cli
    cld
    mov esp, 0x9000
    mov dx, 0x31f
    in al, dx
    out dx, al
    mov dx, 0x307
    in al, dx
    mov [0x200], al
    nic_out 0, 0x21
    nic_out 14, 0x48               ; byte DMA mode for the station PROM
    nic_out 10, 32
    nic_out 11, 0
    nic_out 8, 0
    nic_out 9, 0
    nic_out 0, 0x0a
    mov dx, 0x310
    mov di, 0x208
    mov cx, 32
    rep insb
    mov ebp, [0x208]               ; the first two duplicated MAC bytes
    mov ebx, [0x224]               ; duplicated 57h signature
    mov dx, 0x307
    in al, dx
    mov [0x201], al
    nic_out 7, 0x40
    in al, dx
    mov [0x202], al

    nic_out 0, 0x22
    nic_out 14, 0x49               ; word DMA mode
    nic_out 10, 4
    nic_out 11, 0
    nic_out 8, 0
    nic_out 9, 0x40
    nic_out 0, 0x12
    mov dx, 0x310
    mov ax, 0xcafe
    out dx, ax
    mov ax, 0x1234
    out dx, ax
    mov dx, 0x307
    in al, dx
    mov [0x203], al
    nic_out 7, 0x40

    nic_out 0, 0x22
    nic_out 10, 4
    nic_out 11, 0
    nic_out 8, 0
    nic_out 9, 0x40
    nic_out 0, 0x0a
    mov dx, 0x310
    in ax, dx
    mov [0x204], ax
    in ax, dx
    mov [0x206], ax
    mov dx, 0x308
    in al, dx
    mov cx, ax
    mov dx, 0x307
    in al, dx
    mov si, ax
    xor eax, eax
    jmp 0xf000:0x0800

times 0x0800 - ($ - $$) db 0
    hlt
times 0xfff0 - ($ - $$) db 0
    jmp 0xf000:0
times 0x10000 - ($ - $$) db 0
