bits 16
org 0

    mov eax, 0x12345680
    db 0x82, 0xc0, 0x80          ; ADD AL, 80h
    lahf
    mov [0x200], ax
    db 0xd6                       ; SALC with CF set
    mov [0x202], ax
    clc
    db 0xd6                       ; SALC with CF clear
    mov ebx, 0x87654381
    db 0xd0, 0xf3                ; SHL BL, 1 through group 2 /6
    seto cl
    setc ch
%ifdef CHECK_TEST_ALIAS
    db 0xf6, 0xcb, 0x02          ; TEST BL, 2 through group 3 /1
%else
    test bl, 2
%endif
    setz dl
    mov si, 0x0400
%ifdef CHECK_TEST_ALIAS
    db 0xf7, 0xce, 0, 4          ; TEST SI, 400h through group 3 /1
%else
    test si, 0x400
%endif
    setz dh
    mov byte [0x204], 0x7f
    db 0xf0, 0x82, 0x06, 0x04, 0x02, 0x01 ; LOCK ADD byte [204h], 1
    seto byte [0x205]
    jmp 0xf000:0x0800

times 0x0800-($-$$) db 0
    hlt

times 0xfff0-($-$$) db 0
    jmp 0xf000:0

times 0x10000-($-$$) db 0
