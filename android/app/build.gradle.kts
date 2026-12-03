plugins {
    id("com.android.application")
    id("org.jetbrains.kotlin.android")
}

android {
    namespace = "com.pollutedhub.rhyoliteremote"
    compileSdk = 34

    defaultConfig {
        applicationId = "com.pollutedhub.rhyoliteremote"
        minSdk = 24
        targetSdk = 34
        // GitHub Actions sets these from its run number for every published build (see
        // .github/workflows/android.yml); a local Android Studio build is just "dev" and always older
        versionCode = (System.getenv("VERSION_CODE") ?: "1").toInt()
        versionName = System.getenv("VERSION_NAME") ?: "dev"
    }

    // published builds are all signed with the same key (kept in the repo's GitHub secrets, never in the
    // repo), so each update installs over the last; Android refuses one signed with a different key.
    // A local build without that key just uses Android Studio's own debug key.
    val keystore = System.getenv("REMOTE_KEYSTORE_FILE")?.let { file(it) }?.takeIf { it.exists() }
    signingConfigs {
        if (keystore != null) create("remote") {
            storeFile = keystore
            storePassword = System.getenv("REMOTE_KEYSTORE_PASSWORD")
            keyAlias = "remote"
            keyPassword = System.getenv("REMOTE_KEYSTORE_PASSWORD")
        }
    }

    buildTypes {
        release {
            isMinifyEnabled = false
            signingConfig = signingConfigs.getByName(if (keystore != null) "remote" else "debug")
        }
    }
    compileOptions {
        sourceCompatibility = JavaVersion.VERSION_17
        targetCompatibility = JavaVersion.VERSION_17
    }
    kotlinOptions {
        jvmTarget = "17"
    }
    lint {
        checkReleaseBuilds = false
        abortOnError = false
    }
}

dependencies {
    implementation("androidx.core:core-ktx:1.13.1")
    implementation("androidx.appcompat:appcompat:1.7.0")
    implementation("androidx.recyclerview:recyclerview:1.3.2")
    implementation("com.google.android.material:material:1.12.0")
    implementation("com.squareup.okhttp3:okhttp:4.12.0")
}
