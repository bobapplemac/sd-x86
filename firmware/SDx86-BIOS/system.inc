; The AT CMOS memory fields report KiB above 1 MiB and 64 KiB blocks above 16 MiB.
read_memory_size:
    mov al, 0x34
    call cmos_word
    movzx eax, ax
    test eax, eax
    jz .below_sixteen
    shl eax, 16
    add eax, 0x1000000
    jmp .store
.below_sixteen:
    mov al, 0x17
    call cmos_word
    movzx eax, ax
    shl eax, 10
    add eax, 0x100000
.store:
    mov [fs:RAM_TOP], eax
    ret

cmos_word:
    push bx
    mov bl, al
    call cmos_byte
    mov ah, al
    mov al, bl
    inc al
    call cmos_byte
    xchg al, ah
    pop bx
    ret

cmos_byte:
    push dx
    mov dl, al
    in al, 0x70
    and al, 0x80                  ; preserve the NMI mask
    or al, dl
    out 0x70, al
    in al, 0x71
    pop dx
    ret

initialize_interrupts:
    mov al, 0x11
    out 0x20, al
    out 0xa0, al
    mov al, 8
    out 0x21, al
    mov al, 0x70
    out 0xa1, al
    mov al, 4
    out 0x21, al
    mov al, 2
    out 0xa1, al
    mov al, 1
    out 0x21, al
    out 0xa1, al
    mov al, 0xff
    out 0xa1, al
    mov al, 0xfe
    out 0x21, al                  ; IRQ0 runs the BIOS tick counter
    mov al, 0x36
    out 0x43, al
    xor al, al
    out 0x40, al
    out 0x40, al                  ; divide by 65536
    ret

timer_interrupt:
    push ax
    push ds
    xor ax, ax
    mov ds, ax
    inc dword [BDA_TICKS]
    cmp dword [BDA_TICKS], 0x1800b0
    jb .tick
    mov dword [BDA_TICKS], 0
    inc byte [BDA_MIDNIGHT]
.tick:
    int 0x1c
    mov al, 0x20
    out 0x20, al
    pop ds
    pop ax
    iret

equipment_service:
    push ds
    xor ax, ax
    mov ds, ax
    mov ax, [BDA_EQUIPMENT]
    pop ds
    iret

memory_service:
    push ds
    xor ax, ax
    mov ds, ax
    mov ax, [BDA_MEMORY_KB]
    pop ds
    iret

system_service:
    push bp
    mov bp, sp
    push fs
    cmp eax, 0xe820
    je .e820
    cmp ax, 0xe801
    je .e801
    cmp ah, 0x88
    je .legacy_memory
    cmp ah, 0x24
    je .a20
    jmp .unsupported

.e820:
    cmp edx, 0x534d4150
    jne .unsupported
    cmp ecx, 20
    jb .unsupported
    cmp ebx, 3
    ja .unsupported
    push esi
    push edx
    mov edx, 2                   ; reserved unless selected below
    test ebx, ebx
    jz .conventional
    cmp ebx, 1
    je .low_reserved
    cmp ebx, 2
    je .extended
.rom_alias:
    mov eax, ROM_ALIAS
    mov esi, 0x10000
    jmp .write_entry
.conventional:
    xor eax, eax
    mov esi, LOW_RAM_END
    mov edx, 1
    jmp .write_entry
.low_reserved:
    mov eax, LOW_RAM_END
    mov esi, 0x100000 - LOW_RAM_END
    jmp .write_entry
.extended:
    mov ax, EBDA_SEGMENT
    mov fs, ax
    mov eax, 0x100000
    mov esi, [fs:RAM_TOP]
    sub esi, eax
    jz .skip_extended
    mov edx, 1
    jmp .write_entry
.skip_extended:
    inc ebx
    jmp .rom_alias
.write_entry:
    mov [es:di], eax
    mov dword [es:di+4], 0
    mov [es:di+8], esi
    mov dword [es:di+12], 0
    mov [es:di+16], edx
    cmp ecx, 24
    jb .short_entry
    mov dword [es:di+20], 1
    mov ecx, 24
    jmp .next_entry
.short_entry:
    mov ecx, 20
.next_entry:
    inc ebx
    and ebx, 3
    mov eax, 0x534d4150
    pop edx
    pop esi
    jmp .success

.e801:
    mov al, 0x34
    call cmos_word
    mov bx, ax
    mov al, 0x17
    call cmos_word
    cmp ax, 15 * 1024
    jbe .copy_e801
    mov ax, 15 * 1024
.copy_e801:
    mov cx, ax
    mov dx, bx
    jmp .success
.legacy_memory:
    mov al, 0x17
    call cmos_word
    jmp .success

.a20:
    cmp al, 2
    je .a20_status
    cmp al, 3
    je .a20_methods
    cmp al, 1
    ja .unsupported
    shl al, 1
    out 0x92, al
    jmp .done_a20
.a20_status:
    in al, 0x92
    and al, 2
    shr al, 1
    jmp .done_a20
.a20_methods:
    mov bx, 2
.done_a20:
    xor ah, ah
    jmp .success

.unsupported:
    mov ah, 0x86
    or word [ss:bp+INTERRUPT_FLAGS], 1
    jmp .return
.success:
    and word [ss:bp+INTERRUPT_FLAGS], 0xfffe
.return:
    pop fs
    pop bp
    iret

clock_service:
    push bp
    mov bp, sp
    push ds
    push ax
    xor ax, ax
    mov ds, ax
    pop ax
    test ah, ah
    jz .read_ticks
    cmp ah, 1
    je .set_ticks
    cmp ah, 2
    je .read_time
    cmp ah, 4
    je .read_date
    mov ah, 0x86
    or word [ss:bp+INTERRUPT_FLAGS], 1
    jmp .return
.read_ticks:
    mov dx, [BDA_TICKS]
    mov cx, [BDA_TICKS + 2]
    mov al, [BDA_MIDNIGHT]
    mov byte [BDA_MIDNIGHT], 0
    jmp .success
.set_ticks:
    mov [BDA_TICKS], dx
    mov [BDA_TICKS + 2], cx
    mov byte [BDA_MIDNIGHT], 0
    jmp .success
.read_time:
    call .wait_for_rtc
    mov al, 4
    call cmos_byte
    mov ch, al
    mov al, 2
    call cmos_byte
    mov cl, al
    xor al, al
    call cmos_byte
    mov dh, al
    mov al, 0x0b
    call cmos_byte
    and al, 1
    mov dl, al
    jmp .success
.read_date:
    call .wait_for_rtc
    mov al, 0x32
    call cmos_byte
    mov ch, al
    mov al, 9
    call cmos_byte
    mov cl, al
    mov al, 8
    call cmos_byte
    mov dh, al
    mov al, 7
    call cmos_byte
    mov dl, al
    jmp .success
.wait_for_rtc:
    mov al, 0x0a
    call cmos_byte
    test al, 0x80
    jnz .wait_for_rtc
    ret
.success:
    xor ah, ah
    and word [ss:bp+INTERRUPT_FLAGS], 0xfffe
.return:
    pop ds
    pop bp
    iret
