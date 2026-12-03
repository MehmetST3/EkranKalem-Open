# Third-party notices

The MIT license applies to EkranKalem's own code, documentation and artwork. Third-party components keep their licenses.

| Component | Where it is used | License and source |
| --- | --- | --- |
| Gradle Wrapper 9.4.1 | `android/gradlew`, `android/gradlew.bat`, `android/gradle/wrapper/gradle-wrapper.jar` | [Apache 2.0](Apache-2.0.txt) · [Gradle project](https://github.com/gradle/gradle/tree/v9.4.1) · [official checksums](https://gradle.org/release-checksums/) |
| OkHttp / Okio and Kotlin standard library | Android binaries built locally by Gradle. These libraries are resolved from their published artifacts, not vendored in this repository. | Apache 2.0 · [OkHttp](https://github.com/square/okhttp) · [Okio](https://github.com/square/okio) · [Kotlin](https://github.com/JetBrains/kotlin) |
| NSIS 3.13 | Windows Setup stub and resources | [Original COPYING](COPYING) · [NSIS license and notices](https://nsis.sourceforge.io/License) · [upstream distribution](https://sourceforge.net/projects/nsis/files/NSIS%203/3.13/) |

The Windows ZIP and Setup do not include FFmpeg, .NET runtimes, graphics drivers or the Amyuni driver. Obtain those independently from their respective publishers.
