using System;
using Dolphin.Audio;

// Speech is one short voice, not one retained native voice per syllable.
// Explicit retirement also works when a backend misses its end callback.
internal sealed class DialogueVoice
{
    private readonly Sound? clip;
    private SoundChannel? active;
    internal bool Available {get;private set;}
    internal DialogueVoice(Sound? clip){this.clip=clip;Available=clip!=null;}
    internal void Begin(){Stop();Available=clip!=null;}
    internal bool Pulse()
    {
        if(!Available||clip==null)return false;
        Stop();
        try{active=clip.Play();return true;}
        catch(InvalidOperationException){Available=false;return false;}
    }
    internal void Stop(){active?.Dispose();active=null;}
}
