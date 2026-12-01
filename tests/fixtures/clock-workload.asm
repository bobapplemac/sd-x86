bits 16
org 0

; Build with -DWORKLOAD=integer, masked, interrupt, x87, x87-mixed, memory, rep, idle, or fast-idle.
; The serial protocol is 'R', then 'T' followed by TSC delta, IRQ count,
; start RTC seconds, end RTC seconds, and a check word, all little endian.
; The idle workload emits 'S' after arming the timer.
%ifidni WORKLOAD, idle
    %define idle_count 20
    %define idle_period 59659
%elifidni WORKLOAD, fast-idle
    %define idle_count 1000
    %define idle_period 1193
%endif
%define result 0x0200
%define irq_count (result + 8)
%define rtc_start (result + 12)
%define rtc_stop (result + 13)
%define check_word (result + 14)

start:
    cli
    cld
    xor ax, ax
    mov ds, ax
    mov es, ax
    mov ss, ax
    mov sp, 0xa000
    mov dword [irq_count], 0
    mov word [0x20], irq0
    mov word [0x22], 0xf000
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

    xor al, al
    out 0x70, al
    in al, 0x71
    mov [rtc_start], al
    mov al, 'R'
    call serial_byte
    mov dx, 0x3fd
.drain:
    in al, dx
    test al, 0x40
    jz .drain
    rdtsc
    mov [result], eax
    mov [result + 4], edx

%ifdef idle_count
    mov ax, idle_period
    call start_timer
    mov al, 'S'
    call serial_byte
.wait:
    hlt
    cmp dword [irq_count], idle_count
    jb .wait
    xor eax, eax
%elifidni WORKLOAD, x87
    fninit
    fld1
    fldz
    mov ecx, 500000
.accumulate:
    fadd st0, st1
    dec ecx
    jnz .accumulate
    fistp dword [check_word]
    mov eax, [check_word]
%elifidni WORKLOAD, x87-mixed
    fninit
    mov word [0x0400], 3
    fild word [0x0400]
    fld1
    mov ecx, 250000
.divide_and_multiply:
    fdiv st0, st1
    fmul st0, st1
    dec ecx
    jnz .divide_and_multiply
    fistp dword [check_word]
    mov eax, [check_word]
%elifidni WORKLOAD, memory
    mov dword [0x0400], 1
    xor eax, eax
    mov ecx, 8000000
.read_modify_write:
    mov eax, [0x0400]
    add eax, 2
    mov [0x0400], eax
    dec ecx
    jnz .read_modify_write
%elifidni WORKLOAD, rep
    mov word [0x1000], 0x1234
    mov word [0x4ffe], 0x5678
    mov bx, 500
.copy:
    mov si, 0x1000
    mov di, 0x5000
    mov cx, 0x4000
    rep movsb
    dec bx
    jnz .copy
    mov eax, [0x5000]
    xor ax, [0x8ffe]
%else
%ifidni WORKLOAD, interrupt
    mov ax, 1193                  ; Approximate 1 kHz tick.
    call start_timer
%elifidni WORKLOAD, masked
    mov ax, 1193                  ; Same PIT load, with IRQ0 masked.
    call start_timer
%endif
    xor eax, eax
    xor edx, edx
    mov ecx, 12000000
.integer:
    add eax, 3
    xor edx, eax
    rol edx, 1
    dec ecx
    jnz .integer
%endif

    cli
    mov [check_word], eax
    rdtsc
    sub eax, [result]
    sbb edx, [result + 4]
    mov [result], eax
    mov [result + 4], edx
    xor al, al
    out 0x70, al
    in al, 0x71
    mov [rtc_stop], al
    mov al, 'T'
    call serial_byte
    mov si, result
    mov cx, 18
.report:
    lodsb
    call serial_byte
    loop .report
.park:
    hlt
    jmp .park

start_timer:
    mov bx, ax
    mov al, 0x34
    out 0x43, al
    mov ax, bx
    out 0x40, al
    mov al, ah
    out 0x40, al
    ; Initialize the master after the PIT control write raised OUT.
    mov al, 0x11
    out 0x20, al
    mov al, 8
    out 0x21, al
    mov al, 4
    out 0x21, al
    mov al, 1
    out 0x21, al
%ifidni WORKLOAD, masked
    mov al, 0xff
%else
    mov al, 0xfe
%endif
    out 0x21, al
    sti
    ret

irq0:
    push ax
    inc dword [irq_count]
    mov al, 0x20
    out 0x20, al
    pop ax
    iret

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

times 0xfff0 - ($ - $$) db 0
    jmp 0xf000:0
times 0x10000 - ($ - $$) db 0
