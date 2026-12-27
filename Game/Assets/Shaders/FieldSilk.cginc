#ifndef FENGHUO_FIELD_SILK
#define FENGHUO_FIELD_SILK

// Only materials with an explicit cloth region use this path. The five source
// fabrics have different dye colours. Select those pigments, not all saturated
// fragments: warm skin, hair, gilt trim, metal and horse coats remain neutral.
float _SilkRegion;

float3 FieldSilk(float3 albedo, float metallic, float3 team, float strength)
{
    float3 base = albedo;
    #ifndef UNITY_COLORSPACE_GAMMA
        base = LinearToGammaSpace(base);
        team = LinearToGammaSpace(team);
    #endif
    float lightest = max(base.r,max(base.g,base.b));
    float3 ink = base / max(.04,lightest);
    float coverage = 0.0;
    float value = lightest;
    float weight = 1;
    [branch] if (_SilkRegion < 1.5)
    {
        // The blade file, door crew and wall crew wear carmine. Do not
        // include the orange-brown leather, brass or exposed hands.
        coverage = smoothstep(.17,.43,ink.r-ink.g) * smoothstep(-.049,.065,ink.b-ink.g);
        value = .13 + lightest * 1.36;
        weight = strength / .88;
    }
    else if (_SilkRegion < 2.5)
    {
        coverage = smoothstep(.12,.38,ink.b-max(ink.r,ink.g));
        value = .105 + lightest * 1.31;
        weight = strength / .88;
    }
    else if (_SilkRegion < 3.5)
    {
        coverage = smoothstep(.041,.17,ink.g-ink.r) * smoothstep(-.086,.03,ink.g-ink.b);
        value = .10 + lightest * 1.39;
        weight = strength / .88;
    }
    else if (_SilkRegion < 4.5)
    {
        // Plum velvet on the rider is especially dark where it tucks under the
        // cuirass. Retain its pleats while separating it from brown lamellar.
        coverage = smoothstep(.012,.20,min(ink.r,ink.b)-ink.g)
                   * (1-smoothstep(.35,.74,metallic));
        value = .21 + 1.61 * lightest;
        weight = strength / .64;
    }
    else
    {
        // The saddle skirt and breast cloth are blue slate. Exclude warm bay
        // hair and brown leather rather than shifting the whole horse's hue.
        coverage = smoothstep(.025,.126,ink.b-ink.r)*smoothstep(.005,.072,ink.g-ink.r);
        value = .14 + 1.64 * lightest;
        weight = strength / .38;
    }

    coverage *= smoothstep(.034,.106,lightest) * saturate(weight);
    float3 pigment = team / max(.08,max(team.r,max(team.g,team.b)));
    // Keep the gold trim legible and compensate for warm outdoor illumination.
    float jade = smoothstep(.11,.36,pigment.g-pigment.r) * smoothstep(-.04,.12,pigment.g-pigment.b);
    float3 shade = pigment * float3(1,1.05,1.04);
    shade.b *= 1-.25*jade;
    shade.g *= 1 + .11 * smoothstep(.16,.5,pigment.b-pigment.g);
    // Compress only the upper shoulder; dark folds and stitched highlights survive.
    float hot = max(value-.58,0);
    value = min(value,.58) + hot/(1+hot*2.9);
    float3 woven = saturate(shade * value + .027 + .072*lightest);
    #ifndef UNITY_COLORSPACE_GAMMA
        woven = GammaToLinearSpace(woven);
    #endif
    return lerp(albedo,woven,coverage);
}
#endif
