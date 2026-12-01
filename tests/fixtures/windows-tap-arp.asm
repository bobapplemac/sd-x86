bits 16
org 0

%define packet 0x0200
%define read_page 0x0240

%macro nic_out 2
    mov dx, 0x300 + %1
    mov al, %2
    out dx, al
%endmacro

start:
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
    nic_out 3, 0x46
    nic_out 12, 4                   ; Accept Ethernet broadcast.
    nic_out 14, 0x49
    nic_out 0, 0x61
    nic_out 7, 0x47
    mov byte [read_page], 0x47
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
    call serial_byte

.receive:
    nic_out 0, 0x62
    mov dx, 0x307
    in al, dx
    cmp al, [read_page]
    je .receive
    nic_out 0, 0x22
    nic_out 8, 0
    nic_out 9, [read_page]
    nic_out 10, 64
    nic_out 11, 0
    nic_out 0, 0x0a
    mov dx, 0x310
    in eax, dx
    mov [read_page], ah
    mov di, packet
    mov cx, 30
    rep insw
    nic_out 0, 0x22
    mov dx, 0x303
    mov al, [read_page]
    dec al
    out dx, al
    nic_out 7, 0x41

    ; Accept the host's Ethernet/IPv4 ARP request for the guest address.
    cmp word [packet + 12], 0x0608
    jne .receive
    cmp dword [packet + 14], 0x00080100
    jne .receive
    cmp word [packet + 18], 0x0406
    jne .receive
    cmp word [packet + 20], 0x0100
    jne .receive
    cmp dword [packet + 28], 0x010200c0
    jne .receive
    cmp dword [packet + 38], 0x020200c0
    jne .receive
    mov eax, [packet + 6]
    cmp eax, [packet + 22]
    jne .receive
    mov ax, [packet + 10]
    cmp ax, [packet + 26]
    jne .receive

    mov si, packet + 6
    mov di, packet
    mov cx, 3
    rep movsw
    mov si, station
    mov di, packet + 6
    mov cx, 3
    cs rep movsw
    mov word [packet + 20], 0x0200
    mov si, packet + 6
    mov di, packet + 22
    mov cx, 3
    rep movsw
    mov si, packet
    mov di, packet + 32
    mov cx, 3
    rep movsw
    mov dword [packet + 28], 0x020200c0
    mov dword [packet + 38], 0x010200c0

    nic_out 8, 0
    nic_out 9, 0x40
    nic_out 10, 60
    nic_out 11, 0
    nic_out 0, 0x12
    mov dx, 0x310
    mov si, packet
    mov cx, 30
    rep outsw
    nic_out 4, 0x40
    nic_out 5, 60
    nic_out 6, 0
    nic_out 0, 0x26
    mov al, 'T'
    call serial_byte
    mov si, packet
    mov cx, 6
.report_host:
    lodsb
    call serial_byte
    loop .report_host
.await_step_limit:
    jmp .await_step_limit

serial_byte:
    mov ah, al
    mov dx, 0x3fd
.wait:
    in al, dx
    test al, 0x20
    jz .wait
    mov al, ah
    mov dx, 0x3f8
    out dx, al
    ret

station: db 0x02, 0x53, 0x44, 0x58, 0x38, 0x36

times 0xfff0 - ($ - $$) db 0
    jmp 0xf000:0
times 0x10000 - ($ - $$) db 0
