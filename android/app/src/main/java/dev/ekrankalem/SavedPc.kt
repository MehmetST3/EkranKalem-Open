package dev.ekrankalem

import android.content.Context
import android.security.keystore.KeyGenParameterSpec
import android.security.keystore.KeyProperties
import android.util.Base64
import java.security.GeneralSecurityException
import java.security.KeyStore
import javax.crypto.Cipher
import javax.crypto.KeyGenerator
import javax.crypto.SecretKey
import javax.crypto.spec.GCMParameterSpec

internal class SavedPc(context: Context) {
    private val prefs = context.getSharedPreferences("pc", Context.MODE_PRIVATE)

    fun read(): Pairing? {
        val payload = prefs.getString(Entry, null) ?: return null
        return try {
            val encrypted = Base64.decode(payload, Base64.NO_WRAP)
            if (encrypted.size <= IvSize) return null
            val decrypt = Cipher.getInstance(Algorithm)
            decrypt.init(Cipher.DECRYPT_MODE, key(), GCMParameterSpec(128, encrypted, 0, IvSize))
            val clear = decrypt.doFinal(encrypted, IvSize, encrypted.size - IvSize)
            try { Pairing.parse(clear.toString(Charsets.UTF_8)) } finally { clear.fill(0) }
        } catch (_: GeneralSecurityException) {
            null // The old Android Keystore key may be gone; ask for pairing again.
        } catch (_: IllegalArgumentException) {
            null // A damaged entry is not a usable PC identity.
        } catch (_: java.io.IOException) {
            null
        }
    }

    fun save(pairing: Pairing): Boolean {
        if (!pairing.persistent) return false
        return try {
            val cipher = Cipher.getInstance(Algorithm)
            cipher.init(Cipher.ENCRYPT_MODE, key())
            val clear = pairing.encoded().toByteArray(Charsets.UTF_8)
            val encrypted = try { cipher.doFinal(clear) } finally { clear.fill(0) }
            prefs.edit().putString(Entry, Base64.encodeToString(cipher.iv + encrypted, Base64.NO_WRAP)).commit()
        } catch (_: GeneralSecurityException) {
            false
        } catch (_: java.io.IOException) {
            false
        }
    }

    fun forget() = prefs.edit().remove(Entry).apply()

    private fun key(): SecretKey {
        val store = KeyStore.getInstance("AndroidKeyStore").apply { load(null) }
        (store.getKey(Alias, null) as? SecretKey)?.let { return it }
        val generator = KeyGenerator.getInstance(KeyProperties.KEY_ALGORITHM_AES, "AndroidKeyStore")
        generator.init(KeyGenParameterSpec.Builder(Alias, KeyProperties.PURPOSE_ENCRYPT or KeyProperties.PURPOSE_DECRYPT)
            .setBlockModes(KeyProperties.BLOCK_MODE_GCM)
            .setEncryptionPaddings(KeyProperties.ENCRYPTION_PADDING_NONE).build())
        return generator.generateKey()
    }

    private companion object {
        const val Entry = "paired-pc"
        const val Alias = "ekrankalem-pairing"
        const val Algorithm = "AES/GCM/NoPadding"
        const val IvSize = 12
    }
}
