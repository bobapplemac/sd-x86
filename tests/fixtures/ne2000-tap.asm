bits 16
org 0

%macro nic_out 2
    mov dx, 0x300 + %1
    mov al, %2
    out dx, al
%endmacro

    cli
    cld
    xor ax, ax
    mov ds, ax
    mov es, ax
    mov ss, ax
    mov sp, 0x9000
    nic_out 0, 0x21
    nic_out 1, 0x46
    nic_out 2, 0x80
%ifdef WRAPPED_BOUNDARY
    nic_out 3, 0x45
%else
    nic_out 3, 0x46
%endif
    nic_out 14, 0x49
    nic_out 0, 0x61
%ifdef WRAPPED_BOUNDARY
    nic_out 7, 0x46
%else
    nic_out 7, 0x47
%endif
    nic_out 0, 0x22

    mov dx, 0x3fb
    mov al, 0x80
    out dx, al
    mov dx, 0x3f8
    mov al, 1
    out dx, al
    inc dx
    xor al, al
    out dx, al
    mov dx, 0x3fb
    mov al, 3
    out dx, al
    mov al, 'R'
    call report

    mov dx, 0x307
.receive:
    in al, dx
    test al, 1
    jz .receive

    nic_out 8, 4
%ifdef WRAPPED_BOUNDARY
    nic_out 9, 0x46
%else
    nic_out 9, 0x47
%endif
    nic_out 10, 60
    nic_out 11, 0
    nic_out 0, 0x0a
    mov dx, 0x310
    mov di, 0x200
    mov cx, 30
    rep insw
    cmp word [0x20c], 0xb588
    jne .failed
    cmp byte [0x20e], 0x5a
    jne .failed

    mov dword [0x200], 0xffffffff
    mov word [0x204], 0xffff
    mov dword [0x206], 0x58445302
    mov word [0x20a], 0x3638
    mov byte [0x20e], 0xa5
    nic_out 0, 0x22
    nic_out 8, 0
    nic_out 9, 0x40
    nic_out 10, 60
    nic_out 11, 0
    nic_out 0, 0x12
    mov dx, 0x310
    mov si, 0x200
    mov cx, 30
    rep outsw
    nic_out 4, 0x40
    nic_out 5, 60
    nic_out 6, 0
    nic_out 0, 0x26
    mov dx, 0x304
    in al, dx
    test al, 1
    jz .failed
    mov al, 'T'
    jmp .done
.failed:
    mov al, 'F'
.done:
    call report
    hlt

report:
    push ax
    mov dx, 0x3fd
.wait:
    in al, dx
    test al, 0x20
    jz .wait
    pop ax
    mov dx, 0x3f8
    out dx, al
    ret

times 0xfff0 - ($ - $$) db 0
    jmp 0xf000:0
times 0x10000 - ($ - $$) db 0
