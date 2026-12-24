/* Compare the offline encoder with the actual SDK decoder using a two-track
 * bank built in a temporary directory. Both tracks contain the same signal. */
#include "dnd_audio_codec.h"
#include <assert.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

static unsigned word(const unsigned char *p) {
    return (unsigned)p[0]<<24 | p[1]<<16 | p[2]<<8 | p[3];
}

int main(int argc,char **argv) {
    assert(argc==3);
    FILE *f=fopen(argv[1],"rb");
    assert(f && !fseek(f,0,SEEK_END));
    long length=ftell(f);
    rewind(f);
    unsigned char *bank=malloc(length);
    assert(length>88 && fread(bank,1,length,f)==(size_t)length);
    fclose(f);
    assert(!memcmp(bank,"ATB1",4) && word(bank+4)==2 && word(bank+8)==24);
    unsigned second=word(bank+16);
    assert(second==24+word(bank+12) && second+word(bank+20)==(unsigned)length);
    unsigned char *a=bank+24,*resident=bank+second;
    assert(word(a+4)==1 && word(resident+4)==1 && word(a+16)==word(resident+16));
    assert(word(a+28)==word(resident+28) && word(a+20)==word(resident+20));
    f=fopen(argv[2],"rb");
    assert(f && !fseek(f,0,SEEK_END));
    long encoded=ftell(f);
    rewind(f);
    unsigned char *b=malloc(encoded);
    assert(encoded>32 && fread(b,1,encoded,f)==(size_t)encoded);
    fclose(f);
    assert(word(b+4)==2 && word(a+16)==word(b+16));
    assert(!memcmp(a,"ATM2",4) && !memcmp(b,"ATM2",4) && word(a+28)==word(b+28));
    unsigned frames=word(a+16);
    DndAudioSpan span={.samples=frames,.interleave=8,.stride=16,.channel={0,8}};
    DndAudioSource source={.data=b+32,.size=word(b+20),.codec=1,.channels=2,.samples=frames,
        .rate=word(b+8),.span_count=1,.span=&span};
    int coefficients[]={0,0,2048,0,4096,-2048,3584,-1536,3072,-1024,1536,0,3840,-1824,1856,-896};
    for(int ch=0;ch<2;ch++)memcpy(source.coefficients[ch],coefficients,sizeof(coefficients));
    DndAudioDecoder decoder;
    dnd_audio_decoder_init(&decoder,&source,false);
    unsigned char *decoded=malloc(frames*4);
    assert(dnd_audio_decode(&decoder,decoded,frames)==frames);
    assert(!memcmp(resident+32,decoded,frames*4));
    double signal=0,noise=0;
    for(unsigned i=0;i<frames*4;i+=2){
        double x=(int16_t)(a[32+i]*256+a[33+i]);
        double y=(int16_t)(decoded[i]*256+decoded[i+1]);
        signal+=x*x;
        noise+=(x-y)*(x-y);
    }
    assert(signal>1000*noise);
    free(decoded);
    free(b);
    free(bank);
}
