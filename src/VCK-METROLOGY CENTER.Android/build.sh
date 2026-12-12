#!/usr/bin/env bash
set -euo pipefail
out=$(realpath -m "${1:?Supply an empty build folder}")
bt=${BT:-${ANDROID_HOME}/build-tools/35.0.0}
platform=${PLATFORM:-${ANDROID_HOME}/platforms/android-35/android.jar}
mkdir -p "$out"/{classes,gen}
"$bt/aapt2" compile --dir res -o "$out/resources.zip"
"$bt/aapt2" link -I "$platform" --manifest AndroidManifest.xml --java "$out/gen" -o "$out/base.apk" "$out/resources.zip"
javac --release 8 -encoding UTF-8 -cp "$platform" -d "$out/classes" *.java "$out/gen/sk/b3d/vck/dev/R.java"
javac --release 8 -cp "$out/classes" -d "$out/tests" tests/ClientTest.java
java -ea -cp "$out/classes:$out/tests" sk.b3d.vck.dev.ClientTest
jar cf "$out/classes.jar" -C "$out/classes" .
"$bt/d8" --min-api 26 --lib "$platform" --output "$out" "$out/classes.jar"
cd "$out"
zip -q base.apk classes.dex
"$bt/zipalign" -f -p 4 base.apk aligned.apk
# Development signing only. Never commit a key.
if [[ ! -f dev.jks ]]; then
  keytool -genkeypair -alias androiddev -keystore dev.jks -storepass android -keypass android -keyalg RSA -keysize 3072 -validity 3650 -dname 'CN=VCK Android DEV'
fi
apk=VCK-METROLOGY-CENTER-DEV.apk
"$bt/apksigner" sign --ks dev.jks --ks-pass pass:android --out "$apk" aligned.apk
"$bt/apksigner" verify --verbose "$apk"
"$bt/aapt" dump badging "$apk" > badging.txt
grep -F "launchable-activity: name='sk.b3d.vck.dev.MainActivity'" badging.txt
sha256sum "$apk" > "$apk.sha256"
