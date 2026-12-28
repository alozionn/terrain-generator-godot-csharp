shader_type spatial;
render_mode world_vertex_coords, blend_mix, depth_draw_always, cull_disabled;

// Rivers and lakes: any mesh, wound either way, at any height, with ripples that drift or run along it in place of the simulated waves.
#define WATER_INLAND
#include "include/water.gdshaderinc"
