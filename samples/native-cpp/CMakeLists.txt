cmake_minimum_required(VERSION 3.20)
project(aibou_native_cpp LANGUAGES CXX)
set(CMAKE_CXX_STANDARD 20)
set(CMAKE_CXX_STANDARD_REQUIRED ON)

add_executable(aibou_native_cpp main.cpp)
target_include_directories(aibou_native_cpp PRIVATE "${CMAKE_CURRENT_SOURCE_DIR}/../../src/Aibou.Interop.Native/include")
