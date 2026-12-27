shader_type spatial;
render_mode unshaded, cull_disabled;

#define FOLIAGE_CUTOUT
#define FOLIAGE_BAKE
#include "res://src/features/Terrain/surface/foliage.gdshaderinc"
