shader_type spatial;
render_mode world_vertex_coords, blend_mix, depth_draw_always, cull_disabled;

// The painted style of inland.gdshader. Rivers and lakes: any mesh, wound either way, at any height, with ripples that drift or run along it in place of the simulated waves.
#define WATER_INLAND
#define WATER_PAINTED
#include "include/water.gdshaderinc"
