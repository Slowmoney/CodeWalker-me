#!/bin/sh
# usage: tests/Minimap/suite.sh   - builds (Debug, scratch dir) and runs every harness, prints one line per test and the FAIL lines
HERE=$(dirname "$0")
sh "$HERE/build.sh" | tail -2
for f in "$HERE"/T*.cs; do
  n=$(basename "$f")
  out=$(sh "$HERE/run.sh" "$n" 2>&1)
  p=$(printf '%s\n' "$out" | grep -c '^PASS')
  x=$(printf '%s\n' "$out" | grep -c '^FAIL')
  c=$(printf '%s\n' "$out" | grep -c -i 'xception\|Segmentation\|error CS')
  echo "$n: pass=$p fail=$x crash=$c"
  printf '%s\n' "$out" | grep '^FAIL'
done
