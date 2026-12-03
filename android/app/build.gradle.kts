plugins {
    id("com.android.application") version "9.2.1"
}

android {
    namespace = "dev.ekrankalem"
    compileSdk = 36

    defaultConfig {
        applicationId = "dev.ekrankalem"
        minSdk = 30
        targetSdk = 36
        versionCode = 6
        versionName = "0.6.0"
        testInstrumentationRunner = "dev.ekrankalem.NoteCanvasSmoke"
    }

    buildTypes.create("deviceQa") {
        initWith(buildTypes.getByName("debug"))
        applicationIdSuffix = ".qa"
    }
    testBuildType = "deviceQa"
    sourceSets.getByName("androidTest").assets.directories.add(rootProject.file("../protocol").path)
}

dependencies {
    implementation("com.squareup.okhttp3:okhttp:4.12.0")
}
