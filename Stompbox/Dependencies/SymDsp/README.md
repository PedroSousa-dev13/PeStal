# SymDsp

SymDsp is a C#-based signal processing framework that uses a computer algebra (CAS) system to generate optimized C++ and C# code.

## Inspirations

SymDsp was inspired by two other projects I have worked on: [Faust](https://github.com/grame-cncm/faust) (I did the C# code generation) and [LiveSPICE](https://github.com/dsharlet/LiveSPICE) (I did the VST implementation,
and have a successor project to it in [SpiceForge](https://github.com/mikeoliphant/SpiceForge).

SymDsp uses similar techniques to the [ComputerAlgebra](https://github.com/dsharlet/ComputerAlgebra) system used in LiveSPICE/SpiceForge, and it functions much like Faust.

The main difference between SymDsp and Faust is the language. Faust is a custom, functional language for describing signal flow. SymDsp does something similar, but lives inside the familiar
language framework of C#.

## Status

SymDsp is very much a work in progress. Still, it is mature enough that it has been used to replace most of the (previously faust-generated) guitar effects in [Stompbox](https://github.com/mikeoliphant/Stompbox).
