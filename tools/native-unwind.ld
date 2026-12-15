SECTIONS
{
    /DISCARD/ : { *(EXCLUDE_FILE (*crtbegin.o *crtend.o) .eh_frame .eh_frame.*) }
}
INSERT BEFORE .text;

ASSERT(!DEFINED(_Unwind_RaiseException) && !DEFINED(_Unwind_ForcedUnwind) && !DEFINED(_Unwind_Backtrace),
       "GameCube native dependencies require unwind tables")
