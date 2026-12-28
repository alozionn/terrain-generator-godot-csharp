shader_type spatial;
render_mode world_vertex_coords, blend_mix, depth_draw_always, cull_back, shadows_disabled;

// The open sea: the camera-centred ring grid, moved by the simulated waves. Rivers and lakes: inland.gdshader.
#include "include/water.gdshaderinc"
