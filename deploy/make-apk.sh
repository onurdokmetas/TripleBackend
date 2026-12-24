#!/usr/bin/env bash
# Builds the signed universal APK from Build/TripleCard.aab and deletes the password files whatever happens.
S="${PW_DIR:-/c/Users/onurd/AppData/Local/Temp/triplecard-apk}"; mkdir -p "$S"
SW=$(cygpath -w "$S")
PW='C:\D\Onur\projects\unity\TripleCard'
JAVA="/c/Program Files/Unity/Hub/Editor/6000.6.3f1/Editor/Data/PlaybackEngines/AndroidPlayer/OpenJDK/bin/java.exe"
JAR=$(ls "/c/Program Files/Unity/Hub/Editor/6000.6.3f1/Editor/Data/PlaybackEngines/AndroidPlayer/Tools/"bundletool-all-*.jar | head -1)
JARW=$(cygpath -w "$JAR")

trap 'rm -f "$S/ksp.txt" "$S/kap.txt"' EXIT

rm -f "$S/TripleCard.apks" "$S/universal.apk"
export MSYS2_ARG_CONV_EXCL='*'
"$JAVA" -jar "$JARW" build-apks \
  --bundle="$PW\Build\TripleCard.aab" --output="$SW\TripleCard.apks" --mode=universal \
  --ks="$PW\keystores\triplecard-release.keystore" --ks-key-alias=triplecard \
  --ks-pass="file:$SW\ksp.txt" --key-pass="file:$SW\kap.txt" 2>&1 | tail -3
unset MSYS2_ARG_CONV_EXCL
unzip -o -j "$S/TripleCard.apks" universal.apk -d "$S" | tail -1
ls -la "$S/universal.apk"
