/* Compile against the patched pinned model runtime. The selected character
 * loses its original package before its instances are created. */
#include "model.c"
#include <assert.h>
#include <stdio.h>

bool dnd_device_active(void){return false;}

int main(void){
    unsigned char package[384]={0};
    package[103]=160;
    memcpy(package+112,"ATM3",4);
    memcpy(package+160,"ATEY",4);
    unsigned char *p=package+256;
    memcpy(p,"TNT1",4);
    memcpy(p+4,(unsigned char[]){11,22,33,44,'A'},5);
    memcpy(p+100,(unsigned char[]){99,88,77,66,'B'},5);
    unsigned hash=dnd_model_hash(p,124);
    for(int i=0;i<4;i++)p[124+i]=(unsigned char)(hash>>(24-8*i));

    DndModel m={.ready=true,.textures=1,.length=sizeof(package),.package=package,.budget=4096};
    assert(town_model_textures_init(&m,package));
    m.package=NULL;
    memset(package,0,sizeof(package));
    DndInstance player={.model=&m,.token=1},neighbor={.model=&m,.token=2};
    dnd_instances[0]=&player;dnd_instances[1]=&neighbor;
    assert(animaltown_model_tint(1,1,0x0b16212cu)==1);
    assert(animaltown_model_tint(2,7,0x63584d42u)==1);
    assert(player.town_tint==0x0b16212cu&&neighbor.town_tint==0x63584d42u);
    assert(!animaltown_model_tint(2,7,0x0b16212cu)&&!neighbor.town_tint);
    assert(!animaltown_model_tint(2,3,0x63584d42u));
    assert(animaltown_model_tint(1,0,0)&&!player.town_tint);
    dnd_model_free(m.town_textures,&m.bytes);
    puts("Approved tints survive source retirement and remain private per instance.");
    return 0;
}
