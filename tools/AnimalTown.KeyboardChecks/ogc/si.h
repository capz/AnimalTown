// Minimal host SI fixture. The test drives the pending interrupt explicitly.
#include <assert.h>
#include <stdint.h>
typedef uint32_t u32;
typedef int32_t s32;
typedef void (*Callback)(s32,u32);
enum { SI_ERROR_NO_RESPONSE=8, SI_ERROR_BUSY=128, SI_GC_KEYBOARD=0x08200000 };
#define _CPU_ISR_Disable(level) ((level)=0)
#define _CPU_ISR_Restore(level) ((void)(level))
static Callback pending[4];
static u32 *reply[4],type[4],delay[4];
static u32 SI_DecodeType(u32 value){return value;}
static int SI_IsChanBusy(s32 ch){return pending[ch]!=0;}
static void SI_GetTypeAsync(s32 ch,Callback cb){cb(ch,type[ch]);}
static void SI_Transfer(s32 ch,void *cmd,int len,void *response,int size,Callback cb,u32 us)
{
    assert(ch>0 && ch<4 && !pending[ch] && len==3 && size==8 && *(u32*)cmd==0x54000000);
    pending[ch]=cb;
    reply[ch]=response;
    delay[ch]=us;
}
