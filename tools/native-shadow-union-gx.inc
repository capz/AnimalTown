/* Game ground shader hook, shared environment tint and alpha-preserving stages. */
#include "native-shadow-snow-rim.h"
extern const SuSnowRim *animaltown_snow_rim_view(void);
extern const uint8_t animaltown_snow_rim_pixels[SU_SNOW_RIM_BYTES];
extern int animaltown_shadows_mode(void);
extern const uint8_t *animaltown_path_mask(void);
extern const uint8_t *animaltown_shadows_page(float,float,float*);
extern int animaltown_environment_color(void);
extern int animaltown_light_strength(void);
extern int animaltown_shadow_strength(void);
extern float animaltown_mip_x,animaltown_mip_z,animaltown_mip_radius;
static uint8_t town_shadow_empty[32*32] __attribute__((aligned(32)));
static void town_alpha_pass(int stage){
    GX_SetTevAlphaIn((u8)stage,GX_CA_APREV,GX_CA_ZERO,GX_CA_ZERO,GX_CA_ZERO);
    GX_SetTevAlphaOp((u8)stage,GX_TEV_ADD,GX_TB_ZERO,GX_CS_SCALE_1,GX_TRUE,GX_TEVPREV);
}
/* Blend the shared dirt page on existing ground triangles. A compact I4
 * world mask changes independently of the immutable terrain archive. */
static int town_paths_apply(const DndDrawMaterial *mat,int stage,int half,unsigned *bindings){
    const uint8_t *mask=animaltown_path_mask();
    if(!mask||!mat->secondary)return stage;
    GXTexObj tex;GX_InitTexObj(&tex,(void*)mask,128,128,GX_TF_I4,GX_CLAMP,GX_CLAMP,GX_FALSE);
    GX_InitTexObjLOD(&tex,GX_NEAR,GX_NEAR,0,0,0,GX_FALSE,GX_FALSE,GX_ANISO_1);GX_LoadTexObj(&tex,GX_TEXMAP3);(*bindings)++;
    GX_SetNumTexGens(4);GX_SetTexCoordGen(GX_TEXCOORD1,GX_TG_MTX2x4,GX_TG_TEX0,GX_IDENTITY);
    Mtx uv={{0}};uv[0][0]=uv[1][1]=2.f/128;
    GX_LoadTexMtxImm(uv,GX_TEXMTX7,GX_MTX2x4);GX_SetTexCoordGen(GX_TEXCOORD3,GX_TG_MTX2x4,GX_TG_TEX0,GX_TEXMTX7);
    GX_SetTexCoordScaleManually(GX_TEXCOORD3,GX_FALSE,1,1);GX_SetTexCoordBias(GX_TEXCOORD3,GX_FALSE,GX_FALSE);
    GX_SetTevDirect((u8)stage);GX_SetTevSwapMode((u8)stage,GX_TEV_SWAP0,GX_TEV_SWAP0);
    /* Select the receiver channel consistently across added passes; the
     * mask and following shadow stages consume its alpha. */
    GX_SetTevOrder((u8)stage,GX_TEXCOORD1,GX_TEXMAP1,GX_COLOR0A0);
    GX_SetTevColorIn((u8)stage,GX_CC_ZERO,GX_CC_ZERO,GX_CC_ZERO,GX_CC_TEXC);
    GX_SetTevColorOp((u8)stage,GX_TEV_ADD,GX_TB_ZERO,GX_CS_SCALE_1,GX_TRUE,GX_TEVREG1);town_alpha_pass(stage++);
    if(half){
        GX_SetTevDirect((u8)stage);GX_SetTevSwapMode((u8)stage,GX_TEV_SWAP0,GX_TEV_SWAP0);
        GX_SetTevOrder((u8)stage,GX_TEXCOORD6,GX_TEXMAP6,GX_COLOR_NULL);
        GX_SetTevColorIn((u8)stage,GX_CC_C1,GX_CC_TEXC,GX_CC_C0,GX_CC_ZERO);
        GX_SetTevColorOp((u8)stage,GX_TEV_ADD,GX_TB_ZERO,GX_CS_SCALE_1,GX_TRUE,GX_TEVREG1);town_alpha_pass(stage++);
    }
    GX_SetTevSwapModeTable(GX_TEV_SWAP1,GX_CH_RED,GX_CH_GREEN,GX_CH_BLUE,GX_CH_RED);
    GX_SetTevDirect((u8)stage);GX_SetTevSwapMode((u8)stage,GX_TEV_SWAP0,GX_TEV_SWAP1);
    GX_SetTevOrder((u8)stage,GX_TEXCOORD3,GX_TEXMAP3,GX_COLOR0A0);
    GX_SetTevColorIn((u8)stage,GX_CC_ZERO,GX_CC_ZERO,GX_CC_ZERO,GX_CC_CPREV);
    GX_SetTevColorOp((u8)stage,GX_TEV_ADD,GX_TB_ZERO,GX_CS_SCALE_1,GX_TRUE,GX_TEVPREV);
    GX_SetTevAlphaIn((u8)stage,GX_CA_ZERO,GX_CA_TEXA,GX_CA_RASA,GX_CA_ZERO);
    GX_SetTevAlphaOp((u8)stage,GX_TEV_ADD,GX_TB_ZERO,GX_CS_SCALE_1,GX_TRUE,GX_TEVREG2);stage++;
    GX_SetTevDirect((u8)stage);GX_SetTevSwapMode((u8)stage,GX_TEV_SWAP0,GX_TEV_SWAP0);
    GX_SetTevOrder((u8)stage,GX_TEXCOORD_NULL,GX_TEXMAP_NULL,GX_COLOR0A0);
    GX_SetTevColorIn((u8)stage,GX_CC_CPREV,GX_CC_C1,GX_CC_A2,GX_CC_ZERO);
    GX_SetTevColorOp((u8)stage,GX_TEV_ADD,GX_TB_ZERO,GX_CS_SCALE_1,GX_TRUE,GX_TEVPREV);town_alpha_pass(stage++);
    return stage;
}
static GXColor town_environment_tint(void){
    int rgb=animaltown_environment_color(),alpha=(66*animaltown_shadow_strength()+127)/255;
    return (GXColor){rgb>>16,(rgb>>8)&255,rgb&255,(u8)alpha};
}
static int town_environment_apply(const DndDrawEffect *effect,int stage){
    int slot=effect?effect->uniforms:0;if(slot>=4)return stage;
    if(animaltown_environment_color()==0xffffff)return stage;
    /* Wide TEV RGB must reach its ordinary output clamp before entering
     * an 8-bit TEV multiply input. Otherwise highlights wrap instead of tint. */
    if(effect&&effect->count>0&&(effect->stages[effect->count-1].dest&128)&&!(effect->stages[effect->count-1].dest&64)){
        GX_SetTevDirect((u8)stage);GX_SetTevSwapMode((u8)stage,GX_TEV_SWAP0,GX_TEV_SWAP0);
        GX_SetTevOrder((u8)stage,GX_TEXCOORD_NULL,GX_TEXMAP_NULL,GX_COLOR_NULL);
        GX_SetTevColorIn((u8)stage,GX_CC_ZERO,GX_CC_ZERO,GX_CC_ZERO,GX_CC_CPREV);
        GX_SetTevColorOp((u8)stage,GX_TEV_ADD,GX_TB_ZERO,GX_CS_SCALE_1,GX_TRUE,GX_TEVPREV);town_alpha_pass(stage++);
    }
    GX_SetNumTevStages((u8)(stage+1));GX_SetTevDirect((u8)stage);GX_SetTevSwapMode((u8)stage,GX_TEV_SWAP0,GX_TEV_SWAP0);
    GX_SetTevOrder((u8)stage,GX_TEXCOORD_NULL,GX_TEXMAP_NULL,GX_COLOR_NULL);
    GX_SetTevKColor((u8)slot,town_environment_tint());GX_SetTevKColorSel((u8)stage,GX_TEV_KCSEL_K0+slot);
    GX_SetTevColorIn((u8)stage,GX_CC_ZERO,GX_CC_CPREV,GX_CC_KONST,GX_CC_ZERO);
    GX_SetTevColorOp((u8)stage,GX_TEV_ADD,GX_TB_ZERO,GX_CS_SCALE_1,GX_TRUE,GX_TEVPREV);town_alpha_pass(stage);
    return stage+1;
}
/* Evaluate the signed green-channel difference before cast-shadow tint.
 * TEV's D input retains the signed register value for the final addition. */
extern const uint8_t *animaltown_snow_mask(void);
extern const uint8_t *animaltown_snow_mask_at(float,float,int);
extern int animaltown_snow_layout(int *first_z);
static int town_snow_projection(Mtx uv){
    int first_z,height=animaltown_snow_layout(&first_z);
    uv[0][0]=2.f/128;
    uv[1][1]=8.f/height;
    uv[1][3]=(1-first_z)*4.f/height;
    return height;
}
static void town_snow_bind(const uint8_t *depth,unsigned *bindings){
    GXTexObj tex;
    Mtx uv={{0}};int height=town_snow_projection(uv);
    GX_InitTexObj(&tex,(void*)depth,512,(u16)height,GX_TF_I8,GX_CLAMP,GX_CLAMP,GX_FALSE);
    GX_InitTexObjLOD(&tex,GX_LINEAR,GX_LINEAR,0,0,0,GX_FALSE,GX_FALSE,GX_ANISO_1);
    GX_LoadTexObj(&tex,GX_TEXMAP4);(*bindings)++;
    GX_LoadTexMtxImm(uv,GX_TEXMTX4,GX_MTX2x4);
    GX_SetTexCoordGen(GX_TEXCOORD5,GX_TG_MTX2x4,GX_TG_TEX0,GX_TEXMTX4);
    GX_SetTexCoordScaleManually(GX_TEXCOORD5,GX_FALSE,1,1);
    GX_SetTexCoordBias(GX_TEXCOORD5,GX_FALSE,GX_FALSE);
}
static int town_snow_relief(int stage){
    Mtx uv={{0}};int height=town_snow_projection(uv);
    const float dx=.4f/512,dz=.3f/height;
    uv[0][3]-=dx;uv[1][3]-=dz;
    GX_LoadTexMtxImm(uv,GX_TEXMTX6,GX_MTX2x4);
    uv[0][3]+=2*dx;uv[1][3]+=2*dz;
    GX_LoadTexMtxImm(uv,GX_TEXMTX7,GX_MTX2x4);
    GX_SetTexCoordGen(GX_TEXCOORD3,GX_TG_MTX2x4,GX_TG_TEX0,GX_TEXMTX6);
    GX_SetTexCoordGen(GX_TEXCOORD4,GX_TG_MTX2x4,GX_TG_TEX0,GX_TEXMTX7);
    GX_SetTexCoordScaleManually(GX_TEXCOORD3,GX_FALSE,1,1);
    GX_SetTexCoordScaleManually(GX_TEXCOORD4,GX_FALSE,1,1);
    GX_SetTexCoordBias(GX_TEXCOORD3,GX_FALSE,GX_FALSE);
    GX_SetTexCoordBias(GX_TEXCOORD4,GX_FALSE,GX_FALSE);
    GX_SetTevSwapModeTable(GX_TEV_SWAP3,GX_CH_GREEN,GX_CH_GREEN,GX_CH_GREEN,GX_CH_GREEN);
    GX_SetTevDirect((u8)stage);GX_SetTevSwapMode((u8)stage,GX_TEV_SWAP0,GX_TEV_SWAP3);
    GX_SetTevOrder((u8)stage,GX_TEXCOORD3,GX_TEXMAP4,GX_COLOR_NULL);
    GX_SetTevColorIn((u8)stage,GX_CC_ZERO,GX_CC_ZERO,GX_CC_ZERO,GX_CC_TEXC);
    GX_SetTevColorOp((u8)stage,GX_TEV_ADD,GX_TB_ZERO,GX_CS_SCALE_1,GX_TRUE,GX_TEVREG1);town_alpha_pass(stage++);
    GX_SetTevDirect((u8)stage);GX_SetTevSwapMode((u8)stage,GX_TEV_SWAP0,GX_TEV_SWAP3);
    GX_SetTevOrder((u8)stage,GX_TEXCOORD4,GX_TEXMAP4,GX_COLOR_NULL);
    GX_SetTevColorIn((u8)stage,GX_CC_ZERO,GX_CC_TEXC,GX_CC_ONE,GX_CC_C1);
    GX_SetTevColorOp((u8)stage,GX_TEV_SUB,GX_TB_ZERO,GX_CS_DIVIDE_2,GX_FALSE,GX_TEVREG1);town_alpha_pass(stage++);
    GX_SetTevDirect((u8)stage);GX_SetTevSwapMode((u8)stage,GX_TEV_SWAP0,GX_TEV_SWAP0);
    GX_SetTevOrder((u8)stage,GX_TEXCOORD_NULL,GX_TEXMAP_NULL,GX_COLOR_NULL);
    GX_SetTevColorIn((u8)stage,GX_CC_ZERO,GX_CC_CPREV,GX_CC_ONE,GX_CC_C1);
    GX_SetTevColorOp((u8)stage,GX_TEV_ADD,GX_TB_ZERO,GX_CS_SCALE_1,GX_TRUE,GX_TEVPREV);town_alpha_pass(stage++);
    return stage;
}
/* TerrainSection marks eligible level grass with vertex alpha 254. The
 * raised pass discards every other surface and every fully compressed texel. */
static void town_snow_cutout(int stage,int depth){
    GX_SetAlphaCompare(GX_EQUAL,254,GX_AOP_AND,GX_ALWAYS,0);
    GX_SetTevSwapModeTable(GX_TEV_SWAP3,GX_CH_GREEN,GX_CH_GREEN,GX_CH_GREEN,GX_CH_GREEN);
    GX_SetTevDirect((u8)stage);GX_SetTevSwapMode((u8)stage,GX_TEV_SWAP0,GX_TEV_SWAP3);
    GX_SetTevOrder((u8)stage,depth?GX_TEXCOORD5:GX_TEXCOORD_NULL,depth?GX_TEXMAP4:GX_TEXMAP_NULL,GX_COLOR0A0);
    GX_SetTevColorIn((u8)stage,GX_CC_ZERO,GX_CC_ZERO,GX_CC_ZERO,GX_CC_CPREV);
    GX_SetTevColorOp((u8)stage,GX_TEV_ADD,GX_TB_ZERO,GX_CS_SCALE_1,GX_TRUE,GX_TEVPREV);
    GX_SetTevKAlphaSel((u8)stage,GX_TEV_KASEL_3_4);
    GX_SetTevAlphaIn((u8)stage,GX_CA_KONST,depth?GX_CA_TEXA:GX_CA_ZERO,GX_CA_RASA,GX_CA_ZERO);
    GX_SetTevAlphaOp((u8)stage,GX_TEV_COMP_A8_GT,GX_TB_ZERO,GX_CS_SCALE_1,GX_TRUE,GX_TEVPREV);
}
/* Traffic paths now share the ordinary ground mesh. Reuse their existing I4
 * mask to open the snow layer without rebaking geometry when traffic changes. */
static void town_snow_paths(int stage,int coord,const uint8_t *mask,unsigned *bindings){
    GXTexObj tex;GX_InitTexObj(&tex,(void*)mask,128,128,GX_TF_I4,GX_CLAMP,GX_CLAMP,GX_FALSE);
    GX_InitTexObjLOD(&tex,GX_NEAR,GX_NEAR,0,0,0,GX_FALSE,GX_FALSE,GX_ANISO_1);GX_LoadTexObj(&tex,GX_TEXMAP3);(*bindings)++;
    Mtx uv={{0}};uv[0][0]=uv[1][1]=2.f/128;
    GX_LoadTexMtxImm(uv,GX_TEXMTX5,GX_MTX2x4);GX_SetTexCoordGen((u16)coord,GX_TG_MTX2x4,GX_TG_TEX0,GX_TEXMTX5);
    GX_SetTexCoordScaleManually((u16)coord,GX_FALSE,1,1);GX_SetTexCoordBias((u16)coord,GX_FALSE,GX_FALSE);
    GX_SetTevDirect((u8)stage);GX_SetTevSwapMode((u8)stage,GX_TEV_SWAP0,GX_TEV_SWAP0);
    GX_SetTevOrder((u8)stage,coord,GX_TEXMAP3,GX_COLOR_NULL);
    GX_SetTevColorIn((u8)stage,GX_CC_ZERO,GX_CC_ZERO,GX_CC_ZERO,GX_CC_CPREV);
    GX_SetTevColorOp((u8)stage,GX_TEV_ADD,GX_TB_ZERO,GX_CS_SCALE_1,GX_TRUE,GX_TEVPREV);
    GX_SetTevAlphaIn((u8)stage,GX_CA_TEXA,GX_CA_ZERO,GX_CA_APREV,GX_CA_ZERO);
    GX_SetTevAlphaOp((u8)stage,GX_TEV_COMP_A8_EQ,GX_TB_ZERO,GX_CS_SCALE_1,GX_TRUE,GX_TEVPREV);
}
static int town_shadow_lamp_register(const DndDrawEffect *effect){
    /* WaterWarp owns K0/K1; environment and shadow occupy K2/K3. Its authored
     * stages use only PREV, leaving a regular RGB register for the lamp color.
     * Check reads as well as writes so an effect's zero-initialized input is
     * never repurposed. RGB and alpha registers are independent; the preload
     * below preserves the backend's initial alpha zero. Other layouts retain
     * the existing footer policy, not a claim of general effect composition. */
    if(!effect||effect->uniforms!=2)return 0;
    unsigned used=1;
    for(int i=0;i<effect->count;i++){
        const DndTevStage *s=&effect->stages[i];used|=1u<<(s->dest&3);
        const u8 inputs[]={s->a,s->b,s->c,s->d};
        for(int j=0;j<4;j++)if(inputs[j]>=GX_CC_C0&&inputs[j]<=GX_CC_C2&&!(inputs[j]&1))used|=1u<<(inputs[j]/2);
    }
    for(int reg=GX_TEVREG0;reg<=GX_TEVREG2;reg++)if(!(used&(1u<<reg)))return reg;
    return 0;
}
static int town_snow_rim(int stage,int coord,const SuSnowRim *view,const float *world,unsigned *bindings){
    GXTexObj tex;GX_InitTexObj(&tex,(void*)animaltown_snow_rim_pixels,SU_SNOW_RIM_WIDTH,SU_SNOW_RIM_HEIGHT,GX_TF_I8,GX_CLAMP,GX_CLAMP,GX_FALSE);
    GX_InitTexObjLOD(&tex,GX_LINEAR,GX_LINEAR,0,0,0,GX_FALSE,GX_FALSE,GX_ANISO_1);GX_LoadTexObj(&tex,GX_TEXMAP5);(*bindings)++;
    Mtx uv;su_snow_rim_matrix(view,world,uv);GX_LoadTexMtxImm(uv,GX_TEXMTX3,GX_MTX3x4);
    GX_SetTexCoordGen((u16)coord,GX_TG_MTX3x4,GX_TG_POS,GX_TEXMTX3);
    GX_SetTexCoordScaleManually((u16)coord,GX_FALSE,1,1);GX_SetTexCoordBias((u16)coord,GX_FALSE,GX_FALSE);
    GX_SetTevDirect((u8)stage);GX_SetTevSwapMode((u8)stage,GX_TEV_SWAP0,GX_TEV_SWAP0);
    GX_SetTevOrder((u8)stage,coord,GX_TEXMAP5,GX_COLOR_NULL);
    GX_SetTevKColorSel((u8)stage,GX_TEV_KCSEL_K0_A);
    GX_SetTevColorIn((u8)stage,GX_CC_ZERO,GX_CC_TEXC,GX_CC_KONST,GX_CC_CPREV);
    GX_SetTevColorOp((u8)stage,GX_TEV_ADD,GX_TB_ZERO,GX_CS_SCALE_1,GX_TRUE,GX_TEVPREV);town_alpha_pass(stage);
    return stage+1;
}
static void town_shadow_apply_stage(float x,float z,const float *world,const DndDrawEffect *effect,unsigned *bindings,int stage){
    int mode=animaltown_shadows_mode();if(!mode)return;
    float origin[6];const uint8_t *pixels=animaltown_shadows_page(x,z,origin);
    static int empty_ready;if(!empty_ready){DCFlushRange(town_shadow_empty,sizeof(town_shadow_empty));empty_ready=1;}
    int snow=mode==4||mode==5;
    int solid_snow=snow||mode==7;
    const SuSnowRim *rim_view=solid_snow&&world?animaltown_snow_rim_view():NULL;
    int rim=su_snow_rim_page(rim_view,z,mode==5);
    const uint8_t *depth=snow?animaltown_snow_mask_at(x,z,mode==5):NULL;
    const uint8_t *snow_paths=snow?animaltown_path_mask():NULL;
    /* The solid white pass starts at stage zero and skips the ground texture. */
    if(solid_snow)stage=0;
    GXTexObj tex;int width=(int)origin[3],height=(int)origin[5];GX_InitTexObj(&tex,(void*)(pixels?pixels:town_shadow_empty),(u16)width,(u16)height,GX_TF_IA4,GX_CLAMP,GX_CLAMP,GX_FALSE);
    GX_InitTexObjLOD(&tex,GX_LINEAR,GX_LINEAR,0,0,0,GX_FALSE,GX_FALSE,GX_ANISO_1);GX_LoadTexObj(&tex,GX_TEXMAP2);(*bindings)++;
    /* Relief owns coordinates 3 through 5 when present. Put the optional
     * path and rim generators immediately after the configured coordinates. */
    int base_coords=depth?6:mode==1&&stage>(effect?effect->count:1)?4:3;
    int rim_coord=base_coords+(snow_paths!=NULL);
    GX_SetNumTexGens((u8)(rim_coord+rim));
    GX_SetNumTevStages((u8)(stage+4+(depth?3:0)+snow+(snow_paths!=NULL)+rim));
    if(depth)town_snow_bind(depth,bindings);
    if(!effect||snow)GX_SetTexCoordGen(GX_TEXCOORD1,GX_TG_MTX2x4,GX_TG_TEX0,GX_IDENTITY);
    GX_SetTexCoordScaleManually(GX_TEXCOORD2,GX_FALSE,1,1);GX_SetTexCoordBias(GX_TEXCOORD2,GX_FALSE,GX_FALSE);
    float scaleX=(width-2.f)/(width*origin[2]),scaleZ=(height-2.f)/(height*origin[4]);Mtx uv={{0}};
    if(mode==2){for(int c=0;c<4;c++){uv[0][c]=world[c*4]*scaleX;uv[1][c]=world[c*4+2]*scaleZ;}}
    else{uv[0][0]=(mode==3?4:2)*scaleX;uv[1][1]=(mode==3?4:2)*scaleZ;}
    uv[0][3]+=1.f/width-origin[0]*scaleX;uv[1][3]+=1.f/height-origin[1]*scaleZ;
    GX_LoadTexMtxImm(uv,GX_TEXMTX8,GX_MTX2x4);GX_SetTexCoordGen(GX_TEXCOORD2,GX_TG_MTX2x4,mode==2?GX_TG_POS:GX_TG_TEX0,GX_TEXMTX8);
    GX_SetTevSwapModeTable(GX_TEV_SWAP1,GX_CH_RED,GX_CH_GREEN,GX_CH_BLUE,GX_CH_RED);
    GX_SetTevDirect((u8)stage);GX_SetTevSwapMode((u8)stage,GX_TEV_SWAP0,GX_TEV_SWAP1);
    GX_SetTevOrder((u8)stage,GX_TEXCOORD2,GX_TEXMAP2,GX_COLOR0A0);
    GXColor tint=town_environment_tint(),base=tint;
    if(solid_snow&&!rim){int body=rim_view?rim_view->body:SU_SNOW_BODY;base.r=(base.r*body+127)/255;base.g=(base.g*body+127)/255;base.b=(base.b*body+127)/255;}
    GX_SetTevKColor(GX_KCOLOR2,base);
    if(rim){
        /* Keep the snow body and rim gain in konst storage. Relief can then
         * use the writable TEV registers without supplying the base color. */
        GX_SetTevKColor(GX_KCOLOR0,(GXColor){rim_view->body,rim_view->body,rim_view->body,rim_view->gain});
    }
    GX_SetTevKColorSel((u8)stage,rim?GX_TEV_KCSEL_K0:GX_TEV_KCSEL_K2);
    GX_SetTevColorIn((u8)stage,GX_CC_ZERO,solid_snow?GX_CC_ONE:GX_CC_CPREV,GX_CC_KONST,GX_CC_ZERO);
    GX_SetTevColorOp((u8)stage,GX_TEV_ADD,GX_TB_ZERO,GX_CS_SCALE_1,GX_TRUE,GX_TEVPREV);
    /* Outdoors both packed-map reads gate on raster alpha. Only the indoor
     * position projection uses a konst alpha input for an always-on receiver. */
    if(mode==2)GX_SetTevKAlphaSel((u8)stage,GX_TEV_KASEL_1);
    GX_SetTevAlphaIn((u8)stage,GX_CA_ZERO,GX_CA_TEXA,mode==2?GX_CA_KONST:GX_CA_RASA,GX_CA_ZERO);
    GX_SetTevAlphaOp((u8)stage,GX_TEV_ADD,GX_TB_ZERO,GX_CS_SCALE_1,GX_TRUE,GX_TEVREG2);
    stage++;
    if(rim)stage=town_snow_rim(stage,rim_coord,rim_view,world,bindings);
    GX_SetTevDirect((u8)stage);GX_SetTevSwapMode((u8)stage,GX_TEV_SWAP0,GX_TEV_SWAP0);
    GX_SetTevOrder((u8)stage,GX_TEXCOORD_NULL,GX_TEXMAP_NULL,GX_COLOR0A0);
    if(rim){
        /* Saturate the lit body before applying the environment tint. */
        GX_SetTevKColorSel((u8)stage,GX_TEV_KCSEL_K2);
        GX_SetTevColorIn((u8)stage,GX_CC_ZERO,GX_CC_CPREV,GX_CC_KONST,GX_CC_ZERO);
    }else GX_SetTevColorIn((u8)stage,GX_CC_ZERO,GX_CC_ZERO,GX_CC_ZERO,GX_CC_CPREV);
    GX_SetTevColorOp((u8)stage,GX_TEV_ADD,GX_TB_ZERO,GX_CS_SCALE_1,GX_TRUE,GX_TEVPREV);
    GX_SetTevKAlphaSel((u8)stage,GX_TEV_KASEL_K2_A);
    GX_SetTevAlphaIn((u8)stage,GX_CA_ZERO,GX_CA_A2,GX_CA_KONST,GX_CA_ZERO);
    GX_SetTevAlphaOp((u8)stage,GX_TEV_ADD,GX_TB_ZERO,GX_CS_SCALE_1,GX_TRUE,GX_TEVREG2);
    stage++;
    if(depth)stage=town_snow_relief(stage);
    GX_SetTevDirect((u8)stage);GX_SetTevSwapMode((u8)stage,GX_TEV_SWAP0,GX_TEV_SWAP0);
    GX_SetTevOrder((u8)stage,GX_TEXCOORD2,GX_TEXMAP2,GX_COLOR0A0);
    GX_SetTevKColor(GX_KCOLOR3,(GXColor){35*tint.r/255,49*tint.g/255,66*tint.b/255,255});GX_SetTevKColorSel((u8)stage,GX_TEV_KCSEL_K3);
    GX_SetTevColorIn((u8)stage,GX_CC_CPREV,GX_CC_KONST,GX_CC_A2,GX_CC_ZERO);
    GX_SetTevColorOp((u8)stage,GX_TEV_ADD,GX_TB_ZERO,GX_CS_SCALE_1,GX_TRUE,GX_TEVPREV);
    if(mode==2)GX_SetTevKAlphaSel((u8)stage,GX_TEV_KASEL_1);
    GX_SetTevAlphaIn((u8)stage,GX_CA_ZERO,GX_CA_TEXA,mode==2?GX_CA_KONST:GX_CA_RASA,GX_CA_ZERO);
    GX_SetTevAlphaOp((u8)stage,GX_TEV_ADD,GX_TB_ZERO,GX_CS_SCALE_1,GX_TRUE,GX_TEVREG2);
    stage++;GX_SetTevDirect((u8)stage);GX_SetTevSwapMode((u8)stage,GX_TEV_SWAP0,GX_TEV_SWAP0);
    GX_SetTevOrder((u8)stage,GX_TEXCOORD_NULL,GX_TEXMAP_NULL,GX_COLOR_NULL);
    int strength=animaltown_light_strength(),lamp_register=town_shadow_lamp_register(effect);
    GXColor lamp={220*strength/255,158*strength/255,74*strength/255,0};
    int lamp_input=GX_CC_KONST;
    if(lamp_register){GX_SetTevColor((u8)lamp_register,lamp);lamp_input=GX_CC_C0+2*(lamp_register-GX_TEVREG0);}
    else{lamp.a=255;GX_SetTevKColor(GX_KCOLOR1,lamp);GX_SetTevKColorSel((u8)stage,GX_TEV_KCSEL_K1);}
    GX_SetTevColorIn((u8)stage,GX_CC_ZERO,lamp_input,GX_CC_A2,GX_CC_CPREV);
    GX_SetTevColorOp((u8)stage,GX_TEV_ADD,GX_TB_ZERO,GX_CS_SCALE_1,GX_TRUE,GX_TEVPREV);town_alpha_pass(stage);
    if(snow){town_snow_cutout(stage+1,depth!=NULL);if(snow_paths)town_snow_paths(stage+2,base_coords,snow_paths,bindings);}
}
static inline void town_shadow_apply(float x,float z,const float *world,const DndDrawEffect *effect,unsigned *bindings){
    town_shadow_apply_stage(x,z,world,effect,bindings,effect?effect->count:1);
}
/* The map stores signed distance from a unit circle. One file-backed
 * texture supplies both mip levels. GX reads its half-size tail in place. */
enum { TOWN_MIP_SIDE=128,TOWN_MIP_THRESHOLD=160 };
static uint8_t town_mip_mask[TOWN_MIP_SIDE*TOWN_MIP_SIDE] __attribute__((aligned(32)));
static void town_mip_bind_mask(int coord,unsigned *bindings){
    static int ready;
    if(!ready){
        for(int z=0;z<TOWN_MIP_SIDE;z++)for(int x=0;x<TOWN_MIP_SIDE;x++){
            float dx=x+.5f-TOWN_MIP_SIDE/2,dz=z+.5f-TOWN_MIP_SIDE/2;
            float distance=sqrtf(dx*dx+dz*dz)-TOWN_MIP_SIDE/4;
            unsigned offset=((z/4)*(TOWN_MIP_SIDE/8)+x/8)*32+(z%4)*8+x%8;
            town_mip_mask[offset]=(uint8_t)fmaxf(0,fminf(255,TOWN_MIP_THRESHOLD+distance*24));
        }
        DCFlushRange(town_mip_mask,sizeof(town_mip_mask));ready=1;
    }
    GXTexObj tex;
    GX_InitTexObj(&tex,town_mip_mask,TOWN_MIP_SIDE,TOWN_MIP_SIDE,GX_TF_I8,GX_CLAMP,GX_CLAMP,GX_FALSE);
    GX_InitTexObjLOD(&tex,GX_LINEAR,GX_LINEAR,0,0,0,GX_FALSE,GX_FALSE,GX_ANISO_1);
    GX_LoadTexObj(&tex,GX_TEXMAP4);(*bindings)++;
    float scale=.25f/animaltown_mip_radius;
    Mtx uv={{0}};
    uv[0][0]=uv[1][1]=2*scale; /* Ground UV repeats every two tiles. */
    uv[0][3]=.5f-animaltown_mip_x*scale;uv[1][3]=.5f-animaltown_mip_z*scale;
    GX_LoadTexMtxImm(uv,GX_TEXMTX6,GX_MTX2x4);
    GX_SetTexCoordGen((u16)coord,GX_TG_MTX2x4,GX_TG_TEX0,GX_TEXMTX6);
    GX_SetTexCoordScaleManually((u8)coord,GX_FALSE,1,1);GX_SetTexCoordBias((u8)coord,GX_FALSE,GX_FALSE);
}
static int town_mip_bind_half(const DndDrawTexture *source,int map,int coord,unsigned *bindings){
    if(!source||source->levels<2||source->width<2||source->height<2)return 0;
    unsigned offset=GX_GetTexBufferSize(source->width,source->height,source->format,GX_FALSE,0);
    unsigned bytes=GX_GetTexBufferSize(source->width/2,source->height/2,source->format,GX_FALSE,0);
    if(offset>source->bytes||bytes>source->bytes-offset)return 0;
    GXTexObj tex;
    GX_InitTexObj(&tex,(uint8_t*)source->data+offset,source->width/2,source->height/2,source->format,
        source->sampler_set?source->wrap_s:GX_CLAMP,source->sampler_set?source->wrap_t:GX_CLAMP,GX_FALSE);
    GX_InitTexObjLOD(&tex,GX_LINEAR,GX_LINEAR,0,0,0,GX_FALSE,GX_FALSE,GX_ANISO_1);
    GX_LoadTexObj(&tex,(u8)map);(*bindings)++;
    GX_SetTexCoordGen((u16)coord,GX_TG_MTX2x4,GX_TG_TEX0,GX_IDENTITY);
    GX_SetTexCoordScaleManually((u8)coord,GX_FALSE,1,1);GX_SetTexCoordBias((u8)coord,GX_FALSE,GX_FALSE);
    return 1;
}
static int town_mip_select(int stage,int coord,int half){
    GX_SetTevKColor(GX_KCOLOR0,(GXColor){255,172,255,TOWN_MIP_THRESHOLD});
    GX_SetTevDirect((u8)stage);GX_SetTevSwapMode((u8)stage,GX_TEV_SWAP0,GX_TEV_SWAP0);
    GX_SetTevOrder((u8)stage,coord,GX_TEXMAP4,GX_COLOR_NULL);
    GX_SetTevKColorSel((u8)stage,GX_TEV_KCSEL_K0_A);
    GX_SetTevColorIn((u8)stage,GX_CC_TEXC,GX_CC_KONST,GX_CC_ONE,GX_CC_ZERO);
    GX_SetTevColorOp((u8)stage,GX_TEV_COMP_R8_GT,GX_TB_ZERO,GX_CS_SCALE_1,GX_TRUE,GX_TEVREG0);town_alpha_pass(stage++);
    GX_SetTevDirect((u8)stage);GX_SetTevSwapMode((u8)stage,GX_TEV_SWAP0,GX_TEV_SWAP0);
    GX_SetTevOrder((u8)stage,half,GX_TEXMAP5,GX_COLOR0A0);
    GX_SetTevColorIn((u8)stage,GX_CC_ZERO,GX_CC_TEXC,GX_CC_RASC,GX_CC_ZERO);
    GX_SetTevColorOp((u8)stage,GX_TEV_ADD,GX_TB_ZERO,GX_CS_SCALE_1,GX_TRUE,GX_TEVREG1);town_alpha_pass(stage++);
    GX_SetTevDirect((u8)stage);GX_SetTevSwapMode((u8)stage,GX_TEV_SWAP0,GX_TEV_SWAP0);
    GX_SetTevOrder((u8)stage,GX_TEXCOORD_NULL,GX_TEXMAP_NULL,GX_COLOR_NULL);
    GX_SetTevColorIn((u8)stage,GX_CC_CPREV,GX_CC_C1,GX_CC_C0,GX_CC_ZERO);
    GX_SetTevColorOp((u8)stage,GX_TEV_ADD,GX_TB_ZERO,GX_CS_SCALE_1,GX_TRUE,GX_TEVPREV);town_alpha_pass(stage++);
    return stage;
}
/* Both sides of the pink line sample the same distance field as the switch. */
static int town_mip_line(int stage,int coord){
    GX_SetTevColor(GX_TEVREG1,(GXColor){0,0,0,148});
    GX_SetTevSwapModeTable(GX_TEV_SWAP1,GX_CH_RED,GX_CH_GREEN,GX_CH_BLUE,GX_CH_RED);
    for(int side=0;side<2;side++,stage++){
        GX_SetTevDirect((u8)stage);GX_SetTevSwapMode((u8)stage,GX_TEV_SWAP0,GX_TEV_SWAP1);
        GX_SetTevOrder((u8)stage,coord,GX_TEXMAP4,side?GX_COLOR_NULL:GX_COLOR0A0);
        GX_SetTevColorIn((u8)stage,GX_CC_ZERO,GX_CC_ZERO,GX_CC_ZERO,GX_CC_CPREV);
        GX_SetTevColorOp((u8)stage,GX_TEV_ADD,GX_TB_ZERO,GX_CS_SCALE_1,GX_TRUE,GX_TEVPREV);
        if(side)GX_SetTevKAlphaSel((u8)stage,GX_TEV_KASEL_K0_G);
        GX_SetTevAlphaIn((u8)stage,side?GX_CA_KONST:GX_CA_TEXA,side?GX_CA_TEXA:GX_CA_A1,side?GX_CA_A0:GX_CA_RASA,GX_CA_ZERO);
        GX_SetTevAlphaOp((u8)stage,GX_TEV_COMP_A8_GT,GX_TB_ZERO,GX_CS_SCALE_1,GX_TRUE,GX_TEVREG0);
    }
    GX_SetTevDirect((u8)stage);GX_SetTevSwapMode((u8)stage,GX_TEV_SWAP0,GX_TEV_SWAP0);
    GX_SetTevOrder((u8)stage,GX_TEXCOORD_NULL,GX_TEXMAP_NULL,GX_COLOR_NULL);
    GX_SetTevKColorSel((u8)stage,GX_TEV_KCSEL_K0);
    GX_SetTevColorIn((u8)stage,GX_CC_CPREV,GX_CC_KONST,GX_CC_A0,GX_CC_ZERO);
    GX_SetTevColorOp((u8)stage,GX_TEV_ADD,GX_TB_ZERO,GX_CS_SCALE_1,GX_TRUE,GX_TEVPREV);
    town_alpha_pass(stage);
    return stage+1;
}
static inline void town_shadow_ground(const DndDrawVertex *v,const uint16_t *ix,int count,const DndDrawTexture *texture,const DndDrawMaterial *mat,const float *world,unsigned *bindings){
    int mode=animaltown_shadows_mode();if(mode!=1&&mode!=3&&mode!=4&&mode!=5&&mode!=6&&mode!=7){town_environment_apply(mat->effect,mat->effect?mat->effect->count:1);return;}if(count<3)return;
    int a=0,b=1,c=2;
    for(int i=0;i+2<count;i+=3){a=ix?ix[i]:i;b=ix?ix[i+1]:i+1;c=ix?ix[i+2]:i+2;if(v[a].color&255u)break;}
    /* Every cached ground batch belongs to one 8x8m shadow page. A triangle's
     * interior identifies its 8m page even when a vertex lies on its border. */
    float factor=(mode==3?4.f:2.f)/3;
    int stage=mat->effect?mat->effect->count:1;
    int paths=mode==1&&mat->secondary&&animaltown_path_mask(),gens=0;
    int coord=paths?GX_TEXCOORD4:GX_TEXCOORD3,half=paths?GX_TEXCOORD5:GX_TEXCOORD4,path_half=0;
    if((mode==1||mode==6)&&animaltown_mip_radius>0&&town_mip_bind_half(texture,GX_TEXMAP5,half,bindings)){
        town_mip_bind_mask(coord,bindings);
        stage=town_mip_select(stage,coord,half);
        if(paths)path_half=town_mip_bind_half(mat->secondary,GX_TEXMAP6,GX_TEXCOORD6,bindings);
        if(mode==6)stage=town_mip_line(stage,coord);
        gens=path_half?7:half+1;
    }
    if(paths)stage=town_paths_apply(mat,stage,path_half,bindings);
    town_shadow_apply_stage((v[a].u+v[b].u+v[c].u)*factor,(v[a].v+v[b].v+v[c].v)*factor,world,mat->effect,bindings,stage);
    if(gens)GX_SetNumTexGens((u8)gens);
}
