# Third-Party Diagnostic Tool 3D Assets — Licenses & Provenance

All downloaded assets in this directory are verified **CC0 1.0 (Public Domain)** with native `.fbx` geometry and 2K `.png` PBR textures.

---

## 1. Thermal Scanner (`Thermal/`)
- **Asset Name:** Retro Multimeter (`retro_multimeter`)
- **Creator:** elli moeller
- **Source URL:** https://polyhaven.com/a/retro_multimeter
- **Direct FBX URL:** https://dl.polyhaven.org/file/ph-assets/Models/fbx/2k/retro_multimeter/retro_multimeter_2k.fbx
- **License:** CC0 1.0 Universal (Public Domain) — https://polyhaven.com/license
- **Triangle Count:** 8,948 tris total (2,244 tris handheld body with `retro_multimeter_cables_LOD0` hidden; separate `retro_multimeter_needle_LOD0`, `dial`, `buttons`, `knob`, `handle` meshes)
- **Local Paths:**
  - `Game/Assets/_Project/ThirdParty/DiagnosticTools/Thermal/Resources/retro_multimeter_2k.fbx`
  - `Game/Assets/_Project/ThirdParty/DiagnosticTools/Thermal/Resources/textures/retro_multimeter_diff_2k.png`
  - `Game/Assets/_Project/ThirdParty/DiagnosticTools/Thermal/Resources/textures/retro_multimeter_nor_gl_2k.png`
  - `Game/Assets/_Project/ThirdParty/DiagnosticTools/Thermal/Resources/textures/retro_multimeter_metal_2k.png`
  - `Game/Assets/_Project/ThirdParty/DiagnosticTools/Thermal/Resources/textures/retro_multimeter_rough_2k.png`
  - `Game/Assets/_Project/ThirdParty/DiagnosticTools/Thermal/Resources/textures/retro_multimeter_ao_2k.png`
  - `Game/Assets/_Project/ThirdParty/DiagnosticTools/Thermal/Resources/textures/retro_multimeter_alpha_2k.png`
  - `Game/Assets/_Project/ThirdParty/DiagnosticTools/Thermal/Resources/textures/retro_multimeter_met_smooth_2k.png` *(derived URP Metallic+Smoothness pack from CC0 metal & rough maps)*

---

## 2. UV Inspection Lamp (`UV/`)
- **Asset Name:** Signal Flashlight (`signal_flashlight`)
- **Creator:** Jiří Ptáček
- **Source URL:** https://polyhaven.com/a/signal_flashlight
- **Direct FBX URL:** https://dl.polyhaven.org/file/ph-assets/Models/fbx/2k/signal_flashlight/signal_flashlight_2k.fbx
- **License:** CC0 1.0 Universal (Public Domain) — https://polyhaven.com/license
- **Triangle Count:** 9,730 tris (separate `signal_flashlight_switch`, `signal_flashlight_clip`, `signal_flashlight_signal_r/g/b`, `signal_flashlight_glass`, and `signal_flashlight_light` meshes)
- **Local Paths:**
  - `Game/Assets/_Project/ThirdParty/DiagnosticTools/UV/Resources/signal_flashlight_2k.fbx`
  - `Game/Assets/_Project/ThirdParty/DiagnosticTools/UV/Resources/textures/signal_flashlight_diff_2k.png`
  - `Game/Assets/_Project/ThirdParty/DiagnosticTools/UV/Resources/textures/signal_flashlight_nor_gl_2k.png`
  - `Game/Assets/_Project/ThirdParty/DiagnosticTools/UV/Resources/textures/signal_flashlight_metal_2k.png`
  - `Game/Assets/_Project/ThirdParty/DiagnosticTools/UV/Resources/textures/signal_flashlight_rough_2k.png`
  - `Game/Assets/_Project/ThirdParty/DiagnosticTools/UV/Resources/textures/signal_flashlight_ao_2k.png`
  - `Game/Assets/_Project/ThirdParty/DiagnosticTools/UV/Resources/textures/signal_flashlight_alpha_2k.png`
  - `Game/Assets/_Project/ThirdParty/DiagnosticTools/UV/Resources/textures/signal_flashlight_met_smooth_2k.png` *(derived URP Metallic+Smoothness pack from CC0 metal & rough maps)*

---

## 3. Blood Extractor (`Blood/`) — Manual Drop-In Candidates (Honest Fallback Active)
No non-login direct-download realistic CC0 vintage stainless-steel & glass medical syringe was available from public open repositories without substituting stylized low-poly toys. `BloodExtractorTool.cs` remains cleanly functional with its grounded stainless/frosted-glass vacutainer visuals and includes automatic drop-in detection if you download one of the verified **CC-BY 4.0** realistic models below (login required on Sketchfab) and place its `.fbx`/`.obj` into `Game/Assets/_Project/ThirdParty/DiagnosticTools/Blood/Resources/`:

1. **Medical Syringe** by Alexander Troianovskyi (`@AlexOlTroi`) — **CC Attribution (CC-BY 4.0)**, 6,996 faces
   - https://sketchfab.com/3d-models/22e711221a094a48a6ffe826d3fd6185
2. **WW2 Syringe** by Tactical_Beard (`@Tactical_Beard`) — **CC Attribution (CC-BY 4.0)**, 4,256 faces
   - https://sketchfab.com/3d-models/7c0620856f0444cf8e9bbcd8670b6247
3. **Vintage Syringe** by AK (`@skaf13`) — **CC Attribution (CC-BY 4.0)**, 5,400 faces
   - https://sketchfab.com/3d-models/17e546737e21415cbe21b0ddd9012a4f
