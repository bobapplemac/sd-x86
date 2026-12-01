BITS 32
GLOBAL _start

SECTION .text
_start:
    mov ecx, begin_marker
    mov edx, begin_length
    call write

    mov ecx, before
    call monotonic
    mov eax, 162                 ; nanosleep
    mov ebx, duration
    xor ecx, ecx
    int 0x80
    test eax, eax
    jnz failed
    mov ecx, after
    call monotonic

    mov edi, result_values
    mov eax, [before]
    call hex32
    mov eax, [before + 4]
    call hex32
    mov eax, [after]
    call hex32
    mov eax, [after + 4]
    call hex32

    mov ecx, result_marker
    mov edx, result_length
    call write
    xor ebx, ebx
    jmp exit

failed:
    mov ecx, failure_marker
    mov edx, failure_length
    call write
    mov ebx, 1
exit:
    mov eax, 1
    int 0x80

monotonic:
    mov eax, 265                 ; clock_gettime(CLOCK_MONOTONIC, timespec)
    mov ebx, 1
    int 0x80
    test eax, eax
    jnz failed
    ret

write:
    mov eax, 4
    mov ebx, 1
    int 0x80
    ret

hex32:
    mov ecx, 8
.next_digit:
    rol eax, 4
    mov edx, eax
    and edx, 0x0f
    mov dl, [digits + edx]
    mov [edi], dl
    inc edi
    dec ecx
    jnz .next_digit
    inc edi
    ret

SECTION .data
duration dd 2, 0
digits db "0123456789abcdef"
begin_marker db "SDX86 nanosleep begin", 10
begin_length equ $ - begin_marker
result_marker db "SDX86 nanosleep end "
result_values db "00000000 00000000 00000000 00000000", 10
result_length equ $ - result_marker
failure_marker db "SDX86 nanosleep failed", 10
failure_length equ $ - failure_marker

SECTION .bss
before resd 2
after resd 2
