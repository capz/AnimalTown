/* Check the effect at actual camera/cylinder tangencies, including a translated
 * and rotated archive. Recording the real shader also checks the cheap path. */
static float snow_rim_u(const float uv[3][4],float y,float z){return uv[0][1]*y+uv[0][2]*z+uv[0][3];}
static void native_snow_rim_checks(void){
    const int radius_mm=53051;
    const float radius=radius_mm*.001f,snow=.2f;
    float world[16]={1,0,0,0,0,1,0,0,0,0,1,0,0,0,0,1};
    for(int eye=5400;eye<=7400;eye+=1000)for(int step=0;step<128;step++){
        int focus_mm=step*937+125;float focus=focus_mm*.001f;
        su_snow_rim_view(&test_snow_rim,focus_mm,eye,radius_mm,7200,200,2000);
        assert(test_snow_rim.active&&test_snow_rim.band>0);
        float angle=-focus/radius,c=cosf(angle),s=sinf(angle),scale=(radius+snow)/radius;
        world[5]=world[10]=c*scale;world[6]=s*scale;world[9]=-s*scale;
        world[13]=radius*(c-1)+c*snow;world[14]=focus+radius*s+s*snow;
        float uv[3][4];su_snow_rim_matrix(&test_snow_rim,world,uv);
        for(int terrace=0;terrace<=2;terrace+=2){
            /* Independent circle/eye tangency; raised archive scales its radius. */
            float r=(radius+terrace)*scale,ey=radius+eye*.001f;
            float tangent=atan2f(7.2f,ey)-acosf(r/sqrtf(ey*ey+7.2f*7.2f));
            float logical=focus/radius+tangent;
            float u=snow_rim_u(uv,(radius+terrace)*cosf(logical)-radius,(radius+terrace)*sinf(logical));
            assert(fabsf(u-.5f/32)<.03f);
            logical+=4/radius;
            assert(snow_rim_u(uv,(radius+terrace)*cosf(logical)-radius,(radius+terrace)*sinf(logical))>=31.5f/32);
        }
        assert(!su_snow_rim_page(&test_snow_rim,focus+8,0));
        assert(su_snow_rim_page(&test_snow_rim,focus-32,0));
        assert(su_snow_rim_page(&test_snow_rim,focus+8,1));
    }
    /* Verify tiled lookup continuity and a white endpoint with a darker body. */
    int previous=256;
    for(int x=0;x<32;x++){
        int value=animaltown_snow_rim_pixels[x/8*32+x%8];
        assert(value<=previous&&value>=0);previous=value;
        for(int y=1;y<4;y++)assert(animaltown_snow_rim_pixels[x/8*32+y*8+x%8]==value);
    }
    assert(animaltown_snow_rim_pixels[0]==255&&previous==0);
    su_snow_rim_view(&test_snow_rim,64000,5400,radius_mm,7200,200,2000);
    DndDrawMaterial material={0};
    const DndDrawVertex near[]={{0,32,254},{1,32,254},{0,33,254}};
    const DndDrawVertex far[]={{0,20,254},{1,20,254},{0,21,254}};
    for(int mode=4;mode<=7;mode++){
        if(mode==6)continue;
        shadow_test_mode=mode;
        for(int depth=0;depth<=1;depth++)for(int paths=0;paths<=1;paths++){
            snow_test_ready=depth;path_test_ready=paths;unsigned bindings=0;
            reset_shadow_recording();town_shadow_ground(near,NULL,3,NULL,&material,world,&bindings);
            int stages=alpha_command_count,loads=texture_loads;
            if(mode!=5){assert(texgens<8&&konst_colors[2].r==SU_SNOW_BODY);}
            else{assert(texgens==8);stages--;loads--;}
            bindings=0;reset_shadow_recording();town_shadow_ground(far,NULL,3,NULL,&material,world,&bindings);
            assert(alpha_command_count==stages+1&&texture_loads==loads+1&&texgens==8);
            assert(tev_orders[0].coord==GX_TEXCOORD7&&tev_orders[0].map==GX_TEXMAP5);
            assert(color_commands[0].input[1]==GX_CC_TEXC&&color_commands[0].input[3]==GX_CC_C1&&konst_colors[2].r==255);
            assert(tev_colors[GX_TEVREG1].r==SU_SNOW_BODY&&konst_colors[0].r==255-SU_SNOW_BODY);
            if(mode!=7){
                path_test_alpha=0;assert(footer_alpha_for_raster(0,0,0,254)==254);
                if(depth)assert(footer_alpha_for_raster(0,0,255,254)==0);
                if(paths){path_test_alpha=17;assert(footer_alpha_for_raster(0,0,0,254)==0);}
            }
        }
    }
    test_snow_rim.gain=0;shadow_test_mode=7;
    unsigned off_bindings=0;reset_shadow_recording();town_shadow_ground(far,NULL,3,NULL,&material,world,&off_bindings);
    assert(texgens<8&&konst_colors[2].r==SU_SNOW_BODY&&alpha_command_count==4);
    test_snow_rim.body=128;
    reset_shadow_recording();town_shadow_ground(far,NULL,3,NULL,&material,world,&off_bindings);assert(konst_colors[2].r==128);
    test_snow_rim.body=SU_SNOW_BODY;test_snow_rim.gain=255-SU_SNOW_BODY;
    /* Other receiver scopes do not pay for snow even while the view is active. */
    for(int mode=0;mode<=3;mode++){
        shadow_test_mode=mode;unsigned bindings=0;reset_shadow_recording();
        town_shadow_ground(far,NULL,3,NULL,&material,world,&bindings);assert(texgens<8);
    }
    su_snow_rim_view(&test_snow_rim,0,0,0,0,0,0);assert(!test_snow_rim.active);
    snow_test_ready=path_test_ready=path_test_alpha=0;shadow_test_mode=3;
    puts("Snow horizon GX: 128-byte lookup, foreground bypass, terrace/pan tangencies, one far stage and unchanged cutouts passed");
}
