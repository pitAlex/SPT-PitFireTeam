using System;

// Verify the production pickup timer and refusal with a controlled arrival clock.
internal class LootPickupReplyFixture
{
    class Item { }
    class Weapon : Item { }
    class Loot { public Loot ItemOwner => this; public Item RootItem = new Weapon(); }
    enum EPhraseTrigger { Negative }
    static class Time { public static float time; }
    static class InteractableObjects { public static bool IsTaker(object bot) => true; }
    static bool IsSameLootItem(Item a, Item b) => a == b;
    LootPickupReplyFixture BotOwner => this;
    LootPickupReplyFixture BotTalk => this;
    Loot activeLootItem = new Loot();
    float lootPickupReadyAt, lootPickupAttemptStartedAt;
    bool lootPickupInProgress;
    string pendingWeaponRefusal, ended;
    int attempts, negatives;
    void TrySay(EPhraseTrigger phrase, bool _) => negatives++;
    void SayLootPhrase(EPhraseTrigger phrase) => negatives++;
    void ClearTakeLootState(string reason) => ended = reason;
    void StartLootPickup(Loot loot) => attempts++;

    /* DELAYS */
    /* REJECT */
    void At(float seconds)
    {
        Time.time = 10f + seconds;
        /* TIMING */
    }

    static void Main()
    {
        var pickup = new LootPickupReplyFixture();
        pickup.At(0);
        pickup.At(0.36f);
        if (pickup.attempts != 1 || pickup.negatives != 0) throw new Exception("Normal pickup delayed");
        pickup.lootPickupInProgress = true;
        pickup.lootPickupAttemptStartedAt = Time.time;
        pickup.RejectLoosePickup(pickup.activeLootItem.RootItem, "noSafeWeaponDestination");
        pickup.RejectLoosePickup(pickup.activeLootItem.RootItem, "duplicate");
        pickup.At(2.49f);
        if (pickup.attempts != 1 || pickup.negatives != 0 || pickup.ended != null ||
            pickup.lootPickupInProgress || pickup.lootPickupAttemptStartedAt != 0f) throw new Exception("Early refusal or retry");
        pickup.At(2.51f);
        if (pickup.negatives != 1 || pickup.ended != "noSafeWeaponDestination" ||
            pickup.pendingWeaponRefusal != null || pickup.attempts != 1) throw new Exception("Missing delayed refusal");
        var other = new LootPickupReplyFixture();
        other.RejectLoosePickup(new Weapon(), "stale");
        if (other.pendingWeaponRefusal != null) throw new Exception("Old weapon callback affected new order");
        other.RejectLoosePickup(new Item(), "noSpace");
        if (other.negatives != 1 || other.ended != "noSpace") throw new Exception("Non-weapon refusal delayed");
        Console.WriteLine("Loose pickup timing passed: normal attempt, delayed Negative, duplicate, stale and non-weapon cases.");
    }
}
