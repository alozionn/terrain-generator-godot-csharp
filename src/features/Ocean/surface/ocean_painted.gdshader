shader_type spatial;
render_mode world_vertex_coords, blend_mix, depth_draw_always, cull_back, shadows_disabled;

// The painted style of ocean.gdshader. The open sea: the camera-centred ring grid, moved by the simulated waves. Rivers and lakes: inland.gdshader.
#define WATER_PAINTED
#include "include/water.gdshaderinc"
