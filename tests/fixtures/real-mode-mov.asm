bits 16
org 0

    mov eax, 0x12345678
    mov ah, 0xab
    mov bx, 0xfff0
    mov si, 0x0210
    mov [bx+si], ax
    mov ebx, 0x0200
    mov ecx, 2
    mov [ebx+ecx*4-4], eax
    mov edi, [ecx*4+0x01fc]
    mov dx, [cs:rom_word]
    mov ch, ah
    jmp 0xf000:0x0800

rom_word: dw 0xcafe

times 0x0800-($-$$) db 0
    hlt

times 0xfff0-($-$$) db 0
    jmp 0xf000:0

times 0x10000-($-$$) db 0
