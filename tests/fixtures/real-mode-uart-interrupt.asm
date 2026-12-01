bits 16
org 0

    cli
    xor edx, edx
    mov esp, 0x9000
    mov word [12 * 4], receive_irq
    mov word [12 * 4 + 2], 0xf000
    mov al, 0x11
    out 0x20, al
    mov al, 8
    out 0x21, al
    mov al, 4
    out 0x21, al
    mov al, 1
    out 0x21, al
    mov al, 0xef                  ; IRQ4 only
    out 0x21, al

    mov dx, 0x3fb
    mov al, 0x80
    out dx, al                    ; DLAB
    mov dx, 0x3f8
    mov al, 1
    out dx, al                    ; divisor 1
    inc dx
    xor al, al
    out dx, al
    mov dx, 0x3fb
    mov al, 3
    out dx, al                    ; 8N1
    dec dx
    mov al, 7
    out dx, al                    ; enable and clear FIFO
    mov dx, 0x3fc
%ifdef HOST_INPUT
    mov al, 0x08                  ; OUT2 with the host serial path
%else
    mov al, 0x18
%endif
    out dx, al                    ; loopback and OUT2
    mov dx, 0x3f9
    mov al, 1
    out dx, al                    ; enable receive interrupt
    mov dx, 0x3f8
%ifdef HOST_INPUT
    mov al, 'R'                   ; TX completes after the CPU has reached HLT
%else
    mov al, 0x59
%endif
    out dx, al
    sti
    hlt
    cli
%ifdef HOST_INPUT
    rdtsc
    mov [0x210], eax
    mov [0x214], edx
    mov al, [0x202]
    call transmit
    mov si, 0x210
    mov cx, 8
.report_timestamp:
    lodsb
    call transmit
    loop .report_timestamp
    jmp finish

transmit:
    mov ah, al
    mov dx, 0x3fd
.waiting:
    in al, dx
    test al, 0x20
    jz .waiting
    mov dx, 0x3f8
    mov al, ah
    out dx, al
    ret
%else
    mov dx, 0x3fa
    in al, dx
    mov [0x203], al               ; no interrupt pending after drain
    mov dx, 0x3fd
    in al, dx
    and al, 1
    mov [0x204], al               ; receive data ready cleared
    jmp finish
%endif

receive_irq:
    inc byte [0x200]
    mov dx, 0x3fa
    in al, dx
    mov [0x201], al
    mov dx, 0x3f8
    in al, dx
    mov [0x202], al
    mov al, 0x20
    out 0x20, al
    iret

times 0x0800-($-$$) db 0
finish:
    hlt

times 0xfff0-($-$$) db 0
    jmp 0xf000:0

times 0x10000-($-$$) db 0
