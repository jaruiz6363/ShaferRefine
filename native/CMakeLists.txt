cmake_minimum_required(VERSION 3.20)
project(sfkernel LANGUAGES CXX)
set(CMAKE_CXX_STANDARD 17)
set(CMAKE_CXX_STANDARD_REQUIRED ON)
add_library(sfkernel SHARED sfkernel.cpp)
# Strict IEEE arithmetic, no contraction into fused multiply-adds: the kernel is checked against the C# code to the
# last few bits.
if(MSVC)
  target_compile_options(sfkernel PRIVATE /O2 /fp:precise /W4 /wd4100)
else()
  target_compile_options(sfkernel PRIVATE -O2 -ffp-contract=off -Wall)
endif()
