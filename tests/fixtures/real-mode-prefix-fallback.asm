bits 16
org 0

    mov esp, 0x9000
    mov dword [0x220], 0x00616263
    mov si, 0x220
    mov di, 0x200
    mov cx, 3
    db 0xf2, 0xa4                  ; F2 MOVSB also repeats on the reference CPU.
    mov eax, 0xcafe0000
    mov ebx, 0x1234abcd
    db 0x0f, 0xb7, 0xc3            ; 16-bit destination with a 16-bit source.
    mov ecx, eax
    db 0x0f, 0xbf, 0xc3
    mov edx, eax
    call .return
    mov [0x204], eax
    jmp 0xf000:0x0800
.return:
    db 0xf3, 0x40                  ; F3 ignored by INC AX.
    db 0x67, 0x0f, 0x1f, 0x84, 0x35
    dd 0x80000000                 ; NOP decodes SIB and disp32 without a data access.
    db 0x0f, 0x1e, 0xc3
    db 0xf3, 0x0f, 0x1e, 0xfb     ; ENDBR32 is a legacy NOP.
    db 0xf3, 0xc3                 ; REP RET.

times 0x0800-($-$$) db 0
    hlt

times 0xfff0-($-$$) db 0
    jmp 0xf000:0

times 0x10000-($-$$) db 0
