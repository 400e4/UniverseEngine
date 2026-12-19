# Shader sources

`overview.vert` and `overview.frag` implement the N2.V sphere and annulus
graphics pass. The Vulkan project embeds the source, and Shaderc compiles
the two stages at renderer startup. The transfer-clear benchmark needs no shaders.
