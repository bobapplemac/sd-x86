bits 32
global _start

SYS_EXIT equ 1
SYS_FORK equ 2
SYS_WRITE equ 4
SYS_WAITPID equ 7
SIGSEGV equ 11

section .text
_start:
    xor eax, eax
    mov ax, cs
    and eax, 3
    cmp eax, 3
    jne fail

    mov eax, 0xfedcba98
    shr eax, 4
    imul eax, eax, 3
    cmp eax, 0x2fc962fb
    jne fail
    mov eax, 0x76543210
    xor edx, edx
    mov ecx, 17
    div ecx
    cmp eax, 0x06f5e4d3
    jne fail
    cmp edx, 13
    jne fail

    fninit
    fld1
    fld dword [three]
    fdivp st1, st0
    fstp tword [floating_result]
    cmp dword [floating_result], 0xaaaaaaab
    jne fail
    cmp dword [floating_result+4], 0xaaaaaaaa
    jne fail
    cmp word [floating_result+8], 0x3ffd
    jne fail

    mov eax, SYS_FORK
    int 0x80
    test eax, eax
    js fail
    jz child

    mov ebx, eax
    mov eax, SYS_WAITPID
    mov ecx, child_status
    xor edx, edx
    int 0x80
    cmp eax, ebx
    jne fail
    mov eax, [child_status]
    and eax, 0x7f
    cmp eax, SIGSEGV
    jne fail
    cmp dword [private_word], 0
    jne fail

    mov ecx, pass_message
    mov edx, pass_length
    xor esi, esi
    jmp report

child:
    mov dword [private_word], 0x12345678
    hlt                           ; The guest kernel must handle the CPL3 #GP.
    jmp fail

fail:
    mov ecx, fail_message
    mov edx, fail_length
    mov esi, 1

report:
    mov eax, SYS_WRITE
    mov ebx, 1
    int 0x80
    mov eax, SYS_EXIT
    mov ebx, esi
    int 0x80

section .rodata
three: dd 3.0
pass_message: db "SDX86 userspace integer, x87 and privilege checks passed", 10
pass_length equ $-pass_message
fail_message: db "SDX86 userspace check failed", 10
fail_length equ $-fail_message

section .bss
align 4
private_word: resd 1
child_status: resd 1
floating_result: resb 10

section .note.GNU-stack noalloc noexec nowrite progbits
