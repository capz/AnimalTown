#!/usr/bin/env bash
set -eu
cc -std=c11 -Wall -Wextra -Werror -ffunction-sections -fdata-sections -Iout/sdk-native/include \
  tests/native-room-assets.c out/sdk-native/source/{model,model_animation,verified_copy,aram}.c \
  -Wl,--gc-sections -lm -o out/native-room-assets
out/native-room-assets out/disc/furniture-*.dndmodel
for room in 0 1 2 3; do
  out/native-room-assets out/disc/interior-"$room"-*.dndmodel
done
