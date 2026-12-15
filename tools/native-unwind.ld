SECTIONS
{
    /DISCARD/ :
    {
        /* Startup code references the empty frame list's boundary symbols. */
        *(EXCLUDE_FILE (*crtbegin.o *crtend.o) .eh_frame)
        *(.eh_frame.* .eh_frame_hdr .eh_frame_entry .eh_frame_entry.*)
    }
}

ASSERT(!DEFINED(_Unwind_RaiseException) && !DEFINED(_Unwind_Resume)
       && !DEFINED(_Unwind_ForcedUnwind) && !DEFINED(_Unwind_Backtrace),
       "GameCube native unwinding requires loaded exception frame tables");
