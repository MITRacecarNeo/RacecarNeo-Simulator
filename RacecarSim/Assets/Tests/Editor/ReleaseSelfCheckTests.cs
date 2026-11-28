using System.IO;
using System.Linq;
using NUnit.Framework;

/// <summary>
/// Release self-check for the autograder key at Utilities.KeyFilePath, run by
/// tools/build_release.sh before it builds the players. Skipped when no key file is present,
/// so normal test runs and CI are unaffected.
/// </summary>
public class ReleaseSelfCheckTests
{
    [Test]
    public void ScoreCode_RoundTripsWithTheConfiguredKey()
    {
        if (!File.Exists(Utilities.KeyFilePath))
        {
            Assert.Ignore($"No autograder key at {Utilities.KeyFilePath}; release self-check skipped.");
        }

        byte[] key = Utilities.ParseKeyHex(File.ReadAllText(Utilities.KeyFilePath));
        Assert.IsNotNull(key, $"{Utilities.KeyFilePath} must hold exactly 32 hex characters.");
        Assert.IsTrue(Utilities.HasKey, "Utilities did not load the key file.");

        string payload = AutograderSummary.FormatScorePayload("labi", 17.5f, 20, "release-self-check");
        string code = Utilities.Encrypt(payload);

        StringAssert.IsMatch("^R2[0-9A-F]+$", code);
        Assert.AreEqual(payload, Utilities.DecryptScoreCode(code, key), "The configured key does not decrypt its own score code.");

        byte[] otherKey = key.Select(b => (byte)(b ^ 0x5A)).ToArray();
        Assert.IsNull(Utilities.DecryptScoreCode(code, otherKey), "A different key decrypted the score code.");
    }
}
