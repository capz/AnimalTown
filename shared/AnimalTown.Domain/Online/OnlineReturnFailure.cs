namespace AnimalTown.Online;

// Only fixed invariant texts may become numeric evidence. Unknown errors,
// including messages containing private state, remain reason zero.
public static class OnlineReturnFailure
{
    public static int InvariantReason(Exception error)
    {
        if(error is not InvalidOperationException)return 0;
        return error.Message switch
        {
            "The return checkpoint is incomplete."=>1,
            "The return checkpoint fingerprint differs."=>2,
            "Incomplete save commit" or "Mixed save generations" or "Save commit mismatch"=>3,
            "Wrong save record type or version"=>4,
            "Save record checksum failed"=>5,
            "Select your home card before returning"=>6,
            "This online publication does not belong to the selected home card"=>7,
            "The home card was removed" or "Travel card was removed or changed" or
                "Travel card changed. Recheck both towns" or "Travel town identity changed"=>8,
            "Save readback length differs"=>9,
            "Save readback differs from snapshot"=>10,
            "Save reference mismatch" or "No valid copy of a referenced save record"=>11,
            "Invalid snow checkpoint header" or "Invalid snow checkpoint tile" or
                "Invalid saved snow run" or "Invalid saved snow dent" or "Incomplete snow checkpoint"=>12,
            _=>0
        };
    }
}
