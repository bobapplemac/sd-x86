initialize_serial:
    mov dx, COM1 + 1
    xor al, al
    out dx, al
    mov dx, COM1 + 3
    mov al, 0x80
    out dx, al
    mov dx, COM1
    mov al, 1
    out dx, al
    inc dx
    xor al, al
    out dx, al
    mov dx, COM1 + 3
    mov al, 3                     ; 115200 baud, 8 data bits, no parity, one stop bit
    out dx, al
    inc dx
    mov al, 3                     ; DTR and RTS
    out dx, al
    ret

; AL is preserved so callers can update the logical cursor.
serial_write:
    push ax
    push dx
    mov ah, al
    mov dx, COM1 + 5
.wait:
    in al, dx
    test al, 0x20
    jz .wait
    mov dx, COM1
    mov al, ah
    out dx, al
    pop dx
    pop ax
    ret

print_message:
    mov al, [cs:si]
    inc si
    test al, al
    jz .done
    call serial_write
    jmp print_message
.done:
    ret

video_service:
    push bp
    mov bp, sp
    push ds
    push ax
    xor ax, ax
    mov ds, ax
    pop ax
    cmp ah, 0x00
    je .set_mode
    cmp ah, 0x02
    je .set_cursor
    cmp ah, 0x03
    je .read_cursor
    cmp ah, 0x09
    je .write_repeated
    cmp ah, 0x0e
    je .teletype
    cmp ah, 0x0f
    je .read_mode
    mov ah, 0x86
    or word [ss:bp+INTERRUPT_FLAGS], 1
    jmp .return

.set_mode:
    mov word [BDA_CURSOR], 0
    jmp .success
.set_cursor:
    mov [BDA_CURSOR], dx
    jmp .success
.read_cursor:
    mov cx, [BDA_CURSOR_TYPE]
    mov dx, [BDA_CURSOR]
    jmp .success
.write_repeated:
    push cx
    jcxz .repeat_done
.repeat:
    call serial_write
    loop .repeat
.repeat_done:
    pop cx
    jmp .success
.read_mode:
    mov ah, 80
    mov al, [BDA_VIDEO_MODE]
    xor bh, bh
    jmp .success
.teletype:
    call serial_write
    push dx
    mov dx, [BDA_CURSOR]
    cmp al, 13
    je .carriage_return
    cmp al, 10
    je .new_row
    cmp al, 8
    je .backspace
    inc dl
    cmp dl, 80
    jb .store_cursor
    xor dl, dl
.new_row:
    cmp dh, 24
    jae .store_cursor
    inc dh
    jmp .store_cursor
.carriage_return:
    xor dl, dl
    jmp .store_cursor
.backspace:
    test dl, dl
    jz .store_cursor
    dec dl
.store_cursor:
    mov [BDA_CURSOR], dx
    pop dx
.success:
    and word [ss:bp+INTERRUPT_FLAGS], 0xfffe
.return:
    pop ds
    pop bp
    iret

; INT 16h exposes COM1 input as a single-byte key with scan code zero.
keyboard_service:
    push bp
    mov bp, sp
    push fs
    push dx
    mov dx, EBDA_SEGMENT
    mov fs, dx
    cmp ah, 0x00
    je .get_key
    cmp ah, 0x10
    je .get_key
    cmp ah, 0x01
    je .peek_key
    cmp ah, 0x11
    je .peek_key
    cmp ah, 0x02
    jne .unsupported
    xor al, al                    ; no keyboard modifier state on the serial link
    jmp .done
.get_key:
    call .read_if_ready
    jz .get_key
    mov byte [fs:KEY_PENDING], 0
    jmp .present
.peek_key:
    call .read_if_ready
    jnz .present
    or word [ss:bp+INTERRUPT_FLAGS], 0x40
    jmp .done
.present:
    mov al, [fs:KEY_BYTE]
    xor ah, ah
    and word [ss:bp+INTERRUPT_FLAGS], 0xffbf
    jmp .done
.unsupported:
    mov ah, 0x86
    or word [ss:bp+INTERRUPT_FLAGS], 1
.done:
    pop dx
    pop fs
    pop bp
    iret

.read_if_ready:
    cmp byte [fs:KEY_PENDING], 0
    jne .available
    mov dx, COM1 + 5
    in al, dx
    test al, 1
    jz .available
    mov dx, COM1
    in al, dx
    mov [fs:KEY_BYTE], al
    mov byte [fs:KEY_PENDING], 1
.available:
    ret
