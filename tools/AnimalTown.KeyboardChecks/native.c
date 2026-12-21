#include "../native-keyboard.inc"

static void complete(int ch,u32 keys,u32 error)
{
    Callback cb=pending[ch];
    assert(cb);
    pending[ch]=0;
    reply[ch][0]=0x03000000;
    reply[ch][1]=(keys<<8)|((3^keys^(keys>>8)^(keys>>16))&255);
    cb(ch,error);
}

int main(void)
{
    const int idle=1<<24,more=1<<25;
    assert(!animaltown_keyboard(0) && !animaltown_keyboard(4));
    for(int ch=1;ch<=3;ch++){
        assert(!animaltown_keyboard(ch));
        type[ch]=SI_GC_KEYBOARD;
        assert(!animaltown_keyboard(ch) && !delay[ch]);
        complete(ch,0,0);
        assert(animaltown_keyboard(ch)==idle);
        // All of these taps begin and end between game frames.
        const u32 keys[]={0x610000,0,0x3e0000,0,0x170000,0,0x170000,0};
        for(int i=0;i<8;i++){
            assert(delay[ch]==8000);
            complete(ch,keys[i],0);
            complete(ch,keys[i],0);
        }
        for(int i=0;i<8;i++)assert(animaltown_keyboard(ch)==(idle|(int)keys[i]|(i<7?more:0)));
        assert(animaltown_keyboard(ch)==idle);
        // A corrupt packet must neither type nor disconnect the device.
        Callback corrupt=pending[ch];
        pending[ch]=0;
        reply[ch][1]=0x17000000;
        corrupt(ch,0);
        assert(animaltown_keyboard(ch)==idle && pending[ch]);
        complete(ch,0x170000,0);
        complete(ch,0,SI_ERROR_NO_RESPONSE);
        type[ch]=SI_ERROR_NO_RESPONSE;
        assert(!animaltown_keyboard(ch) && !pending[ch]);
    }
    type[1]=SI_GC_KEYBOARD;
    assert(!animaltown_keyboard(1));
    for(int i=0;i<65;i++)complete(1,i%2?0x170000:0,0);
    assert(!pending[1]);
    for(int i=0;i<16;i++)
        assert(animaltown_keyboard(1)==(idle|(i%2?0:0x170000)|(i<15?more:0)));
    assert(pending[1]);
}
