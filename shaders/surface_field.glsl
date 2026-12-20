struct Query { vec4 directionSeason; vec4 seedRadiusTempWater; vec4 airGeoAgeMorph; vec4 erosionVolcanicLatitudeSeason; vec4 lapseHeatTidalTilt; vec4 reliefCoastMountainValley; vec4 sourceRockColor; vec4 sourceAccentColor; vec4 sourceGasColor; vec4 sourceIceTint; vec4 sourceLiquidAbsorption; vec4 sourceLiquidScatter; ivec4 flags; vec4 sites[87]; };
struct Result { vec4 warpEdge; vec4 masks; vec4 relief; vec4 climate; vec4 elevation; vec4 morphology; vec4 material; vec4 materialWeights0; vec4 materialWeights1; };
layout(std430, set=0, binding=0) readonly buffer SurfaceBodies { Query items[]; } inputData;

const int Q=4096;
uint hash24(ivec3 p) { uvec3 k=uvec3(p); uint h=k.x*0x8da6b343u ^ k.y*0xd8163841u ^ k.z*0xcb1ab31fu; h=(h^(h>>16u))*0x7feb352du; h=(h^(h>>15u))*0x846ca68bu; return (h^(h>>16u))>>8u; }
uint khash(ivec3 p) { return hash24(p)>>12u; }
float randv(int x,int y,int z) { return float(hash24(ivec3(x,y,z)))/16777216.0; }
int lerpI(int a,int b,int t) { return (a*(Q-t)+b*t+2048)/Q; }
int smoothI(int t) { int u=(t*t+2048)/Q; return (u*(3*Q-2*t)+2048)/Q; }
int noiseI(ivec3 p) { ivec3 i=p>>12; ivec3 f=p-i*Q; f=ivec3(smoothI(f.x),smoothI(f.y),smoothI(f.z)); return lerpI(lerpI(lerpI(int(khash(i)),int(khash(i+ivec3(1,0,0))),f.x),lerpI(int(khash(i+ivec3(0,1,0))),int(khash(i+ivec3(1,1,0))),f.x),f.y),lerpI(lerpI(int(khash(i+ivec3(0,0,1))),int(khash(i+ivec3(1,0,1))),f.x),lerpI(int(khash(i+ivec3(0,1,1))),int(khash(i+ivec3(1,1,1))),f.x),f.y),f.z); }
int fbmI(ivec3 p) { int v=0; for(int i=0;i<5;i++){ v+=noiseI(p)*(16>>i); p=p*2+ivec3(70861); } return v; }
ivec3 canon(vec3 q,float seed,int f) { ivec3 a; for(int i=0;i<3;i++) a[i]=int(floor((floor(q[i]*1048576.0)+floor(randv(int(seed),101+i,0)*2097152.0))*float(f)/256.0+0.5)); return a; }
float fb(vec3 p) { precise vec3 scaled=p*4096.0; precise vec3 shifted=scaled+0.5; return float(fbmI(ivec3(floor(shifted))))/131072.0; }
float sm(float a,float b,float x) { precise float delta=x-a; precise float width=b-a; precise float ratio=delta/width; precise float t=clamp(ratio,0.0,1.0); precise float square=t*t; precise float twice=2.0*t; precise float curve=3.0-twice; precise float result=square*curve; return result; }
vec3 site(Query d,int i) { return d.sites[i].xyz; }
vec3 normCpu(vec3 a) { precise float x2=a.x*a.x; precise float y2=a.y*a.y; precise float z2=a.z*a.z; precise float xy=x2+y2; precise float xyz=xy+z2; precise float len=sqrt(xyz); precise float inv=1.0/len; return a*inv; }
float distCpu(vec3 a,vec3 b) { precise float x=a.x+(-b.x); precise float y=a.y+(-b.y); precise float z=a.z+(-b.z); precise float x2=x*x; precise float y2=y*y; precise float z2=z*z; precise float xy=x2+y2; precise float xyz=xy+z2; return sqrt(xyz); }
float drain(vec3 q,float seed) { int a=fbmI(canon(q,seed,4)); ivec3 p=canon(q,seed,12); p+=ivec3(int(floor((float(a)*3.0+16.0)/32.0))); return float(noiseI(p))/4096.0; }

float morphologyNoise(vec3 s,vec3 offset,float frequency) { precise vec3 shifted=s+offset; precise vec3 scaled=shifted*frequency; return fb(scaled); }

Result evaluate(Query d) {
 vec3 q=d.directionSeason.xyz; float season=d.directionSeason.w,seed=d.seedRadiusTempWater.x,radius=d.seedRadiusTempWater.y,temp=d.seedRadiusTempWater.z,water=d.seedRadiusTempWater.w;
 float air=d.airGeoAgeMorph.x,geo=d.airGeoAgeMorph.y,age=d.airGeoAgeMorph.z,morph=d.airGeoAgeMorph.w;
 float erosion=d.erosionVolcanicLatitudeSeason.x,volcanic=d.erosionVolcanicLatitudeSeason.y,latCool=d.erosionVolcanicLatitudeSeason.z,seasonAmp=d.erosionVolcanicLatitudeSeason.w;
 float lapse=d.lapseHeatTidalTilt.x,transport=clamp(air*d.lapseHeatTidalTilt.y,0.0,0.95),tidal=d.lapseHeatTidalTilt.z,tilt=d.lapseHeatTidalTilt.w;
 vec3 s=q+vec3(randv(int(seed),101,0),randv(int(seed),102,0),randv(int(seed),103,0))*2.0;
 ivec3 c=canon(q,seed,5); vec3 wn=vec3(fbmI(c)/131072.0,fbmI(c+ivec3(31*4096))/131072.0,fbmI(c+ivec3(71*4096))/131072.0);
 precise vec3 warpNoise=wn-0.5; precise vec3 warpScaled=warpNoise*0.16; precise vec3 warpInput=q+warpScaled; vec3 w=normCpu(warpInput); float fine=fb(s*43.0),province=fb(s*3.5),coast=fb(s*13.0);
 ivec3 wi=canon(q,seed,5); vec3 raw;
 for(int i=0;i<3;i++){ float y=q[i]*8388608.0; float rounded=floor(y+0.5); if(y-floor(y)==0.5) rounded=floor(y)+(int(floor(y))%2==0?0.0:1.0); raw[i]=rounded+floor((float(fbmI(wi+ivec3(0,31,71)[i]*4096))-65536.0)*256.0/25.0+0.5); }
 float ul=length(raw/8388608.0); vec3 uq=raw/(8388608.0*ul); float first=1e30,second=1e30; ivec3 ca=ivec3(0),cb=ivec3(0);
 for(int i=0;i<12;i++){ vec3 st=site(d,i); ivec3 ci=ivec3(roundEven(st*8388608.0)); float dd=length(uq-vec3(ci)/8388608.0); if(dd<first){second=first;cb=ca;first=dd;ca=ci;}else if(dd<second){second=dd;cb=ci;} }
 float dotv=dot(raw/8388608.0,vec3(ca-cb)/8388608.0); float nn=dot(vec3(cb)/8388608.0,vec3(cb)/8388608.0)-dot(vec3(ca)/8388608.0,vec3(ca)/8388608.0);
 float edge=abs((2.0*dotv/ul+nn)/max(first+second,1e-8)),ridge=exp(-edge*35.0)*geo,land=-1.0;
 for(int j=0;j<7;j++) if(float(j)<=2.0+morph*4.0){int k=j+80;float size=d.sites[k].w;precise float sd=distCpu(w,site(d,k));precise float landRatio=sd/size;precise float candidate=1.0-landRatio;land=max(land,candidate);}
 precise float coastDelta=coast-0.45;precise float roughScale=coastDelta*2.0;precise float landAdjust=d.reliefCoastMountainValley.y*roughScale;precise float landAdjusted=land+landAdjust;land=landAdjusted;
 float continental=sm(-0.30,0.36,land),upland=sm(0.05,0.5,land),mountain=exp(-edge*28.0)*geo*upland*(0.3+0.7*fb(s*19.0));
 float drainage=pow(max(0.0,1.0-abs(drain(q,seed)-0.5)*2.0),9.0);
 precise float continentOffset=continental-0.48; precise float continentPart=continentOffset*d.reliefCoastMountainValley.x;
 precise float mountainPart=mountain*d.reliefCoastMountainValley.z;
 precise float fineOffset=fine-0.5; precise float fineScale=fineOffset*0.003; precise float erosionScale=erosion*0.8; precise float fineDamping=1.0-erosionScale; precise float finePart=fineScale*fineDamping;
 precise float valleyPart0=drainage*d.reliefCoastMountainValley.w; precise float valleyPart1=valleyPart0*erosion; precise float valleyPart=valleyPart1*upland;
 precise float sum0=continentPart+mountainPart; precise float sum1=sum0+finePart; precise float h=sum1-valleyPart;
 precise float provinceOffset=province-0.5; precise float provincePart=provinceOffset*0.025;
 precise float ridgeScale0=0.009*fb(s*18.0); precise float ridgeScale=0.004+ridgeScale0; precise float ridgePart=ridge*ridgeScale;
 precise float fineScale2=fineOffset*0.004; precise float erosionScale2=erosion*0.85; precise float fineDamping2=1.0-erosionScale2; precise float finePart2=fineScale2*fineDamping2;
 precise float target0=provincePart+ridgePart; precise float target=target0+finePart2; precise float waterBlend=1.0-sm(0.005,0.09,water);
 precise float oldPart=h*(1.0-waterBlend); precise float newPart=target*waterBlend; precise float hBlended=oldPart+newPart; h=hBlended;float base=h;
 ivec3 impact=canon(q,seed,36);
 for(int i=0;i<48;i++){int j=i+20;float hr=randv(j,int(seed),41),rad=0.018+0.20*hr*hr*hr;float ds=distCpu(q,site(d,j))/rad;ds*=1.0+0.22*(float(fbmI(impact+ivec3(j*4096)))/131072.0-0.5);float strength=(randv(j,int(seed),19)<=0.25+0.7*age?1.0:0.0)*(1.0-erosion*0.96)*(1.0-volcanic*0.8);float bowl=-(1.0-sm(0.12,1.0,ds))+0.32*exp(-pow(abs(ds-1.0)*7.0,2.0))+0.22*exp(-ds*ds*65.0)*sm(0.06,0.16,rad);h+=rad*0.10*strength*bowl;}
 float crater=h-base;precise float seaRoot=sqrt(water);precise float seaOffset=seaRoot*0.030;precise float sea=-0.013+seaOffset;
 precise float oceanLo=sea-0.0005; precise float oceanHi=sea+0.0005; precise float oceanSmooth=sm(oceanLo,oceanHi,h); precise float ocean=water>=0.015?1.0-oceanSmooth:0.0;
 float t=temp+latCool*(0.33-abs(q.y)*abs(q.y))*(1.0-transport*0.6)+sin(season*6.2831853)*tilt*q.y*seasonAmp*(1.0-transport*0.5)-min(75.0,max(0.0,h-sea)*(radius/1000.0)*lapse*0.12)+q.z*tidal*(1.0-transport)*(d.flags.x!=0?1.0:0.0);
 if(d.flags.y==2){ float macro=morphologyNoise(s,vec3(0),0.72); float basin=morphologyNoise(s,vec3(17.25,-8.5,4.75),1.35); float chain=morphologyNoise(s,vec3(-3.5,11.75,22.0),5.25); float climateDamp=clamp(1.0-erosion*0.55,0.2,1.0); float rocky=d.flags.z!=0?0.0:1.0; float extra=rocky*(macro-0.5)*0.018+rocky*(basin-0.5)*0.006*climateDamp+rocky*ridge*(0.3+0.7*chain)*0.006*(1.0-age*0.45); extra*=min(1.0,250000.0/radius)*(1.0-0.5*intBitsToFloat(d.flags.w)); h+=extra; t-=min(18.0,max(0.0,extra)*(radius/1000.0)*lapse*0.08); }
 ocean=water>=0.015?1.0-sm(oceanLo,oceanHi,h):0.0;
 float frost=clamp(intBitsToFloat(d.flags.w)*clamp((205.0-t)/100.0,0.0,1.0),0.0,1.0);
 float wet=clamp(water*(1.0-ocean)*clamp((t-245.0)/85.0,0.0,1.0),0.0,1.0);
 float basalt=clamp(volcanic*(0.35+0.65*ridge),0.0,1.0);
 float sediment=clamp(wet*(0.25+0.75*erosion)*(1.0-basalt),0.0,1.0);
 float iron=clamp((0.10+0.48*geo+0.12*volcanic)*(1.0-0.35*intBitsToFloat(d.flags.w)),0.0,1.0);
 float regolith=clamp((0.25+0.5*age+0.25*(1.0-geo))*(1.0-sediment),0.0,1.0);
 vec4 weights0=vec4(1.0-max(frost,sediment),iron,basalt,sediment); vec2 weights1=vec2(regolith,frost);
 float weightSum=weights0.x+weights0.y+weights0.z+weights0.w+weights1.x+weights1.y; weights0/=weightSum; weights1/=weightSum;
 float detail=sin(q.x*71.0+q.y*37.0+q.z*53.0+seed*0.017)*0.035;
 vec3 albedo=vec3(0.24,0.20,0.17)*weights0.x+vec3(0.29,0.25,0.20)*weights0.y+vec3(0.31,0.16,0.12)*weights0.z+vec3(0.42,0.31,0.18)*weights0.w+vec3(0.34,0.25,0.19)*weights1.x+vec3(0.72,0.78,0.86)*weights1.y;
 float roughness=clamp(0.86-0.32*weights1.y-0.2*weights0.w-0.14*weights0.z+0.08*weights1.x,0.18,0.98);
 Result r; r.warpEdge=vec4(w,edge);r.masks=vec4(land,continental,upland,mountain);r.relief=vec4(drainage,ridge,fine,province);r.climate=vec4(coast,base,crater,t);r.elevation=vec4(h,h*radius,t,ocean);r.morphology=d.flags.y==2?vec4(morphologyNoise(s,vec3(0),0.72),morphologyNoise(s,vec3(17.25,-8.5,4.75),1.35),morphologyNoise(s,vec3(-3.5,11.75,22.0),5.25),0):vec4(0);r.material=vec4(clamp(albedo+vec3(detail),0.0,1.0),roughness);r.materialWeights0=weights0;r.materialWeights1=vec4(weights1,0,0);return r;
}

// Source shading only needs elevation at the wind and finite-difference samples.
// Keep the v1 height arithmetic in the same order as evaluate(), but skip climate,
// morphology-v2, and material outputs that those callers discard.
float evaluateHeightV1(Query d) {
 vec3 q=d.directionSeason.xyz; float seed=d.seedRadiusTempWater.x,water=d.seedRadiusTempWater.w;
 float geo=d.airGeoAgeMorph.y,morph=d.airGeoAgeMorph.w;
 float erosion=d.erosionVolcanicLatitudeSeason.x,volcanic=d.erosionVolcanicLatitudeSeason.y;
 vec3 s=q+vec3(randv(int(seed),101,0),randv(int(seed),102,0),randv(int(seed),103,0))*2.0;
 ivec3 c=canon(q,seed,5); vec3 wn=vec3(fbmI(c)/131072.0,fbmI(c+ivec3(31*4096))/131072.0,fbmI(c+ivec3(71*4096))/131072.0);
 precise vec3 warpNoise=wn-0.5; precise vec3 warpScaled=warpNoise*0.16; precise vec3 warpInput=q+warpScaled; vec3 w=normCpu(warpInput);
 float fine=fb(s*43.0),province=fb(s*3.5),coast=fb(s*13.0);
 ivec3 wi=canon(q,seed,5); vec3 raw;
 for(int i=0;i<3;i++){float y=q[i]*8388608.0;float rounded=floor(y+0.5);if(y-floor(y)==0.5)rounded=floor(y)+(int(floor(y))%2==0?0.0:1.0);raw[i]=rounded+floor((float(fbmI(wi+ivec3(0,31,71)[i]*4096))-65536.0)*256.0/25.0+0.5);}
 float ul=length(raw/8388608.0);vec3 uq=raw/(8388608.0*ul);float first=1e30,second=1e30;ivec3 ca=ivec3(0),cb=ivec3(0);
 for(int i=0;i<12;i++){vec3 st=site(d,i);ivec3 ci=ivec3(roundEven(st*8388608.0));float dd=length(uq-vec3(ci)/8388608.0);if(dd<first){second=first;cb=ca;first=dd;ca=ci;}else if(dd<second){second=dd;cb=ci;}}
 float dotv=dot(raw/8388608.0,vec3(ca-cb)/8388608.0);float nn=dot(vec3(cb)/8388608.0,vec3(cb)/8388608.0)-dot(vec3(ca)/8388608.0,vec3(ca)/8388608.0);
 float edge=abs((2.0*dotv/ul+nn)/max(first+second,1e-8)),ridge=exp(-edge*35.0)*geo,land=-1.0;
 for(int j=0;j<7;j++)if(float(j)<=2.0+morph*4.0){int k=j+80;float size=d.sites[k].w;precise float sd=distCpu(w,site(d,k));precise float landRatio=sd/size;precise float candidate=1.0-landRatio;land=max(land,candidate);}
 precise float coastDelta=coast-0.45;precise float roughScale=coastDelta*2.0;precise float landAdjust=d.reliefCoastMountainValley.y*roughScale;precise float landAdjusted=land+landAdjust;land=landAdjusted;
 float continental=sm(-0.30,0.36,land),upland=sm(0.05,0.5,land),mountain=exp(-edge*28.0)*geo*upland*(0.3+0.7*fb(s*19.0));
 float drainage=pow(max(0.0,1.0-abs(drain(q,seed)-0.5)*2.0),9.0);
 precise float continentOffset=continental-0.48;precise float continentPart=continentOffset*d.reliefCoastMountainValley.x;
 precise float mountainPart=mountain*d.reliefCoastMountainValley.z;precise float fineOffset=fine-0.5;precise float fineScale=fineOffset*0.003;
 precise float erosionScale=erosion*0.8;precise float fineDamping=1.0-erosionScale;precise float finePart=fineScale*fineDamping;
 precise float valleyPart0=drainage*d.reliefCoastMountainValley.w;precise float valleyPart1=valleyPart0*erosion;precise float valleyPart=valleyPart1*upland;
 precise float sum0=continentPart+mountainPart;precise float sum1=sum0+finePart;precise float h=sum1-valleyPart;
 precise float provinceOffset=province-0.5;precise float provincePart=provinceOffset*0.025;precise float ridgeScale0=0.009*fb(s*18.0);
 precise float ridgeScale=ridgeScale0+0.004;precise float ridgePart=ridge*ridgeScale;precise float fineScale2=fineOffset*0.004;
 precise float erosionScale2=erosion*0.85;precise float fineDamping2=1.0-erosionScale2;precise float finePart2=fineScale2*fineDamping2;
 precise float target0=provincePart+ridgePart;precise float target=target0+finePart2;precise float waterBlend=1.0-sm(0.005,0.09,water);
 precise float oldPart=h*(1.0-waterBlend);precise float newPart=target*waterBlend;precise float hBlended=oldPart+newPart;h=hBlended;float base=h;
 ivec3 impact=canon(q,seed,36);
 for(int i=0;i<48;i++){int j=i+20;float hr=randv(j,int(seed),41),rad=0.018+0.20*hr*hr*hr;float ds=distCpu(q,site(d,j))/rad;ds*=1.0+0.22*(float(fbmI(impact+ivec3(j*4096)))/131072.0-0.5);float strength=(randv(j,int(seed),19)<=0.25+0.7*d.airGeoAgeMorph.z?1.0:0.0)*(1.0-erosion*0.96)*(1.0-volcanic*0.8);float bowl=-(1.0-sm(0.12,1.0,ds))+0.32*exp(-pow(abs(ds-1.0)*7.0,2.0))+0.22*exp(-ds*ds*65.0)*sm(0.06,0.16,rad);h+=rad*0.10*strength*bowl;}
 return h;
}

float evaluateHeight(Query d) { return d.flags.y==1?evaluateHeightV1(d):evaluate(d).elevation.x; }

// Diagnostic material archetypes alter only the final appearance calculation.
// The evaluated height, temperature, direction, mesh and camera remain unchanged.
void applyMaterialContrast(inout Result r, Query d, int prototype) {
 float geo=d.airGeoAgeMorph.y, age=d.airGeoAgeMorph.z;
 float water=d.seedRadiusTempWater.w, erosion=d.erosionVolcanicLatitudeSeason.x;
 float volcanic=d.erosionVolcanicLatitudeSeason.y, iceFraction=intBitsToFloat(d.flags.w);
 if(prototype==17){water=0.0;iceFraction=0.95;}
 else if(prototype==18){geo=0.98;volcanic=0.05;iceFraction=0.0;}
 else if(prototype==19){geo=0.2;volcanic=0.98;iceFraction=0.0;}
 else {water=0.95;erosion=0.98;volcanic=0.02;iceFraction=0.0;}
 float t=prototype==17?-60.0:r.climate.w, ocean=r.elevation.w, ridge=r.relief.y;
 float frost=clamp(iceFraction*clamp((205.0-t)/100.0,0.0,1.0),0.0,1.0);
 float wet=clamp(water*(1.0-ocean)*clamp((t-245.0)/85.0,0.0,1.0),0.0,1.0);
 float basalt=clamp(volcanic*(0.35+0.65*ridge),0.0,1.0);
 float sediment=clamp(wet*(0.25+0.75*erosion)*(1.0-basalt),0.0,1.0);
 float iron=clamp((0.10+0.48*geo+0.12*volcanic)*(1.0-0.35*iceFraction),0.0,1.0);
 float regolith=clamp((0.25+0.5*age+0.25*(1.0-geo))*(1.0-sediment),0.0,1.0);
 vec4 w0=vec4(1.0-max(frost,sediment),iron,basalt,sediment);vec2 w1=vec2(regolith,frost);
 float sum=w0.x+w0.y+w0.z+w0.w+w1.x+w1.y;w0/=sum;w1/=sum;
 float seed=d.seedRadiusTempWater.x;vec3 q=d.directionSeason.xyz;
 float detail=sin(q.x*71.0+q.y*37.0+q.z*53.0+seed*0.017)*0.035;
 vec3 albedo=vec3(0.24,0.20,0.17)*w0.x+vec3(0.29,0.25,0.20)*w0.y+
  vec3(0.31,0.16,0.12)*w0.z+vec3(0.42,0.31,0.18)*w0.w+
  vec3(0.34,0.25,0.19)*w1.x+vec3(0.72,0.78,0.86)*w1.y;
 float rough=clamp(0.86-0.32*w1.y-0.2*w0.w-0.14*w0.z+0.08*w1.x,0.18,0.98);
 r.material=vec4(clamp(albedo+vec3(detail),0.0,1.0),rough);r.materialWeights0=w0;r.materialWeights1=vec4(w1,0,0);
}
