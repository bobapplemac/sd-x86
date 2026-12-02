identify_disk:
    push es
    mov ax, EBDA_SEGMENT
    mov es, ax
    mov dx, 0x3f6
    mov al, 2
    out dx, al                    ; poll primary status with ATA IRQ disabled
    mov dx, 0x1f6
    mov al, 0xa0
    out dx, al
    inc dx
    in al, dx
    cmp al, 0xff
    je .missing
    test al, al
    jz .missing
    mov al, 0xec
    out dx, al
    call ata_wait_data
    jc .return

    mov dx, 0x1f0
    mov di, IDENTIFY_BUFFER
    mov cx, 256
    rep insw
    test word [fs:IDENTIFY_BUFFER + 49*2], 0x200
    jz .missing
    mov eax, [fs:IDENTIFY_BUFFER + 60*2]
    test eax, eax
    jz .missing
    mov [fs:DISK_SECTORS], eax
    mov ax, [fs:IDENTIFY_BUFFER + 1*2]
    mov [fs:DISK_CYLINDERS], ax
    mov ax, [fs:IDENTIFY_BUFFER + 3*2]
    mov [fs:DISK_HEADS], ax
    mov ax, [fs:IDENTIFY_BUFFER + 6*2]
    mov [fs:DISK_TRACK], ax
    call ata_wait_idle
    jmp .return
.missing:
    stc
.return:
    pop es
    ret

ATA_READ   equ 0x20
ATA_WRITE  equ 0x30
ATA_VERIFY equ 0x44              ; BIOS operation. Use ATA READ and discard the data.

ata_read:
    mov dl, ATA_READ
; Transfer CX sectors at EAX through ES:DI, or verify them without a memory buffer.
; DL selects the operation. Return AH/CF as status and CX as completed sectors.
; FS points to the EBDA. Preserve BP and SI, which can hold the BIOS frame and DAP.
ata_transfer:
    push bp
    push si
    push cx
    movzx bp, dl
    mov si, cx
    test cx, cx
    jz .bad_sector
    movzx ebx, cx
    add ebx, eax
    jc .bad_sector
    cmp ebx, [fs:DISK_SECTORS]
    ja .bad_sector

    cmp bp, ATA_VERIFY
    je .issue_command
    movzx ebx, di
    movzx edx, cx
    shl edx, 9
    add ebx, edx
    cmp ebx, 0x10000
    ja .bad_boundary

.issue_command:
    mov ebx, eax
    shr eax, 24
    or al, 0xe0
    mov dx, 0x1f6
    out dx, al
    mov dx, 0x1f2
    mov al, cl
    out dx, al
    inc dx
    mov eax, ebx
    out dx, al
    inc dx
    mov al, ah
    out dx, al
    inc dx
    shr eax, 16
    out dx, al
    mov dx, 0x1f7
    mov ax, bp
    cmp al, ATA_VERIFY
    jne .send_command
    mov al, ATA_READ
.send_command:
    out dx, al

    call ata_wait_data
    jc .return
.sector:
    mov dx, 0x1f0
    mov cx, 256
    cmp bp, ATA_WRITE
    je .write
    cmp bp, ATA_VERIFY
    je .discard_words
    rep insw
    jmp .read_done
.discard_words:
    in ax, dx
    loop .discard_words
.read_done:
    dec si
    jz .finish_read
    call ata_wait_data
    jnc .sector
    jmp .return
.finish_read:
    call ata_wait_idle
    jmp .return
.write:
    push si
    mov si, di
    es rep outsw
    mov di, si
    pop si
    ; Count a write only after status confirms that the device accepted it.
    cmp si, 1
    je .finish_write
    call ata_wait_data
    jc .return
    dec si
    jmp .sector
.finish_write:
    call ata_wait_idle
    jc .return
    dec si
    jmp .return
.bad_sector:
    mov ah, 4
    jmp .return
.bad_boundary:
    mov ah, 9
.return:
    pop cx
    sub cx, si
    pop si
    pop bp
    test ah, ah
    jz .return_status
    stc
.return_status:
    ret

; BL selects the expected DRQ bit. The status read also acknowledges INTRQ.
ata_wait_data:
    mov bl, 8
    jmp ata_wait
ata_wait_idle:
    xor bl, bl
ata_wait:
    mov dx, 0x1f7
    xor cx, cx
.poll:
    in al, dx
    cmp al, 0xff
    je .timeout
    test al, 0x80
    jnz .retry
    test al, 0x21                 ; device fault or error
    jnz .device_error
    test al, 0x40
    jz .retry
    and al, 8
    cmp al, bl
    je .ready
.retry:
    loop .poll
.timeout:
    mov ah, 0x80
    stc
    ret
.device_error:
    mov dx, 0x1f1
    in al, dx
    mov ah, 4
    test al, 0x10                 ; IDNF
    jnz .failed
    mov ah, 0x20
.failed:
    stc
    ret
.ready:
    xor ah, ah
    ret

disk_service:
    push bp
    mov bp, sp
    pushad
    push es
    push fs
    cld
    mov bx, EBDA_SEGMENT
    mov fs, bx
    cmp dl, BOOT_DRIVE
    jne .invalid
    cmp dword [fs:DISK_SECTORS], 0
    je .not_ready
    cmp ah, 0
    je .reset
    cmp ah, 1
    je .last_status
    cmp ah, 2
    je .chs_read
    cmp ah, 8
    je .geometry
    cmp ah, 0x41
    je .extensions
    cmp ah, 0x42
    je .extended_read
    cmp ah, 0x43
    je .extended_write
    cmp ah, 0x44
    je .extended_verify
    cmp ah, 0x47
    je .extended_seek
    cmp ah, 0x48
    je .describe
    jmp .invalid

.reset:
    mov dx, 0x3f6
    mov al, 6
    out dx, al
    mov cx, 512
.reset_delay:
    in al, dx
    loop .reset_delay
    mov al, 2
    out dx, al
    call ata_wait_idle
    jmp .result

.last_status:
    mov ah, [fs:DISK_LAST_STATUS]
    jmp .result

.chs_read:
    test al, al
    jz .invalid
    cmp al, 127
    ja .invalid
    mov di, [ss:bp+SAVED_BX]             ; caller's BX
    movzx eax, ch
    movzx ebx, cl
    and ebx, 0xc0
    shl ebx, 2
    or eax, ebx
    movzx ebx, word [fs:DISK_CYLINDERS]
    cmp eax, ebx
    jae .bad_sector
    movzx ebx, word [fs:DISK_HEADS]
    movzx edx, dh
    cmp edx, ebx
    jae .bad_sector
    imul eax, ebx
    add eax, edx
    movzx ebx, word [fs:DISK_TRACK]
    and ecx, 0x3f
    jz .bad_sector
    cmp ecx, ebx
    ja .bad_sector
    imul eax, ebx
    lea eax, [eax + ecx - 1]
    movzx cx, byte [ss:bp+SAVED_AX]
    call ata_read
    mov [ss:bp+SAVED_AX], cl             ; sectors completed
    jmp .result

.geometry:
    mov ax, [fs:DISK_CYLINDERS]
    dec ax
    cmp ax, 1023
    jbe .encode_cylinder
    mov ax, 1023
.encode_cylinder:
    mov ch, al
    and ah, 3
    ror ah, 2
    or ah, [fs:DISK_TRACK]
    mov cl, ah
    mov dh, [fs:DISK_HEADS]
    dec dh
    mov dl, 1
    mov [ss:bp+SAVED_CX], cx
    mov [ss:bp+SAVED_DX], dx
    xor ah, ah
    jmp .success

.extensions:
    cmp word [ss:bp+SAVED_BX], 0x55aa
    jne .invalid
    mov word [ss:bp+SAVED_BX], 0xaa55
    mov word [ss:bp+SAVED_CX], 1          ; extended disk access
    mov ah, 0x30
    jmp .success

.extended_read:
    mov dl, ATA_READ
    jmp .extended_transfer
.extended_write:
    cmp al, 1                     ; 0 and 1 both request a write without verification.
    ja .invalid                   ; AH=48h advertises no write-with-verify support.
    mov dl, ATA_WRITE
    jmp .extended_transfer
.extended_verify:
    mov dl, ATA_VERIFY
.extended_transfer:
    call .validate_packet
    jc .invalid
    mov cx, [si+2]
    mov word [si+2], 0
    cmp cx, 127
    ja .invalid
    cmp dword [si+12], 0
    jne .bad_sector
    mov eax, [si+8]
    cmp dl, ATA_VERIFY
    je .transfer
    cmp dword [si+4], -1          ; The optional flat-address buffer is unavailable.
    je .invalid
    mov di, [si+4]
    mov es, [si+6]
.transfer:
    call ata_transfer
    mov [si+2], cx
    jmp .result

.extended_seek:
    call .validate_packet
    jc .invalid
    cmp dword [si+12], 0
    jne .bad_sector
    mov eax, [si+8]
    cmp eax, [fs:DISK_SECTORS]
    jae .bad_sector
    ; Raw-image storage has no positioning delay.
    xor ah, ah
    jmp .success

.validate_packet:
    cmp si, 0xfff0
    ja .invalid_packet
    cmp byte [si], 0x10
    jb .invalid_packet
    cmp byte [si+1], 0
    jne .invalid_packet
    clc
    ret
.invalid_packet:
    stc
    ret

.describe:
    cmp word [si], 0x1a
    jb .invalid
    cmp si, 0xffe6
    ja .invalid
    cmp word [si], 0x1e
    jb .short_description
    cmp si, 0xffe2
    ja .invalid
    mov word [si], 0x1e
    mov dword [si+26], -1         ; No Device Parameter Table Extension.
    jmp .describe_geometry
.short_description:
    mov word [si], 0x1a
.describe_geometry:
    mov word [si+2], 2             ; geometry valid
    movzx eax, word [fs:DISK_CYLINDERS]
    mov [si+4], eax
    movzx eax, word [fs:DISK_HEADS]
    mov [si+8], eax
    movzx eax, word [fs:DISK_TRACK]
    mov [si+12], eax
    mov eax, [fs:DISK_SECTORS]
    mov [si+16], eax
    cmp eax, 15_482_880
    jbe .describe_size
    mov word [si+2], 0
.describe_size:
    mov dword [si+20], 0
    mov word [si+24], 512
    xor ah, ah
    jmp .success

.invalid:
    mov ah, 1
    jmp .error
.bad_sector:
    mov ah, 4
    jmp .error
.not_ready:
    mov ah, 0x80
    jmp .error
.result:
    test ah, ah
    jz .success
.error:
    mov [fs:DISK_LAST_STATUS], ah
    or word [ss:bp+INTERRUPT_FLAGS], 1
    jmp .return
.success:
    mov byte [fs:DISK_LAST_STATUS], 0
    and word [ss:bp+INTERRUPT_FLAGS], 0xfffe
.return:
    mov [ss:bp+SAVED_AH], ah
    pop fs
    pop es
    popad
    pop bp
    iret
