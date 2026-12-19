/* Final RGB interpolation after lighting. Preserve texture alpha and cutouts. */
static void town_body_mix(int stage,GXColor color) {
    if(stage>=16)return;
    GX_SetNumTevStages((u8)(stage+1));
    GX_SetTevDirect((u8)stage);
    GX_SetTevSwapMode((u8)stage,GX_TEV_SWAP0,GX_TEV_SWAP0);
    GX_SetTevOrder((u8)stage,GX_TEXCOORD_NULL,GX_TEXMAP_NULL,GX_COLOR_NULL);
    GX_SetTevColor(GX_TEVREG2,color);
    GX_SetTevColorIn((u8)stage,GX_CC_CPREV,GX_CC_C2,GX_CC_A2,GX_CC_ZERO);
    GX_SetTevColorOp((u8)stage,GX_TEV_ADD,GX_TB_ZERO,GX_CS_SCALE_1,GX_TRUE,GX_TEVPREV);
    town_alpha_pass(stage);
}

static void town_villager_tint(int stage,unsigned width) {
    if(width<128)town_body_mix(stage,(GXColor){255,0,255,width==32?160:80});
}
