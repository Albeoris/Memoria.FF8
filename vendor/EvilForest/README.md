# EvilForest FFVIII authoring backend

The FFVIII compiler and its shared field authoring types are from [Albeoris/EvilForest](https://github.com/Albeoris/EvilForest), revision `79a7f8321f6737edffc6694189ca2e90e46b4223`, under the included MIT license.

The product uses its centrally pinned Roslyn package and grants the mod compiler access to the JSM representation for incremental linking. The selected game installation supplies all original field programs and assets.

Memoria builds these libraries for .NET 10. The upstream standalone target is .NET 8. Memoria exports generated C# source and compiles source edits into native field operations.
