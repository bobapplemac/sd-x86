bits 16
org 0

    cli
    mov sp, 0x9000
    mov word [8 * 4], timer_irq
    mov word [8 * 4 + 2], 0xf000
    mov al, 0x11                  ; initialize primary PIC, 8086 mode
    out 0x20, al
    mov al, 8
    out 0x21, al
    mov al, 4
    out 0x21, al
    mov al, 1
    out 0x21, al
    mov al, 0xfe                  ; only IRQ0 is unmasked
    out 0x21, al
    mov al, 0x30                  ; PIT channel 0, mode 0, low then high
    out 0x43, al
    mov ax, 500
    out 0x40, al
    mov al, ah
    out 0x40, al
    sti
    hlt                           ; wake only when the counter reaches zero
    cli
    mov al, 0x38                  ; mode 4, software-triggered strobe
    out 0x43, al
    mov ax, 500
    out 0x40, al
    mov al, ah
    out 0x40, al
    sti
    hlt                           ; a second IRQ on the strobe's rising edge
    cli
    mov al, 0xff
    out 0x21, al

    xor al, al
    out 0x61, al                  ; disable channel 2 gate
    mov al, 0xb0                  ; channel 2, mode 0, low then high
    out 0x43, al
    xor al, al
    out 0x42, al
    inc al
    out 0x42, al                  ; divisor 256
    in al, 0x61
    and al, 0x20
    mov [0x201], al
    mov al, 1
    out 0x61, al                  ; gate starts timing, speaker remains disabled
pit_wait:
    in al, 0x61
    and al, 0x20
    jz pit_wait
    mov [0x202], al

    mov al, 0x0a
    out 0x70, al
    mov al, 0x26                  ; normal divider, 1024 Hz periodic event
    out 0x71, al
    mov al, 0x0b
    out 0x70, al
    mov al, 0x42                  ; 24 hour, BCD, periodic IRQ enabled
    out 0x71, al
    mov al, 0x0c
    out 0x70, al
    in al, 0x71                   ; drain any earlier RTC event
rtc_wait:
    in al, 0x71
    test al, 0x80
    jz rtc_wait
    mov [0x203], al
    in al, 0x71                   ; reading status C clears the event
    mov [0x204], al
    mov al, 0x0b
    out 0x70, al
    in al, 0x71
    mov [0x205], al
    mov al, 7
    out 0x70, al
    in al, 0x71
    mov [0x206], al
    mov al, 8
    out 0x70, al
    in al, 0x71
    mov [0x207], al
    xor dx, dx
    jmp finish

timer_irq:
    push ax
    inc byte [0x200]
    mov al, 0x20
    out 0x20, al
    pop ax
    iret

times 0x0800-($-$$) db 0
finish:
    hlt

times 0xfff0-($-$$) db 0
    jmp 0xf000:0

times 0x10000-($-$$) db 0
