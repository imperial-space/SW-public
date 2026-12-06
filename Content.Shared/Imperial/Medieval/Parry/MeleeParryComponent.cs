using Robust.Shared.Audio;
using Robust.Shared.GameStates;

namespace Content.Shared.MeleeParry.Components
{
    [RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
    public sealed partial class MeleeParryComponent : Component
    {
        [DataField, AutoNetworkedField] // reconcile predicted parry timing.
        [ViewVariables(VVAccess.ReadOnly)]
        public TimeSpan ParriedTime = TimeSpan.Zero;

        [DataField]
        public string ParryEffectSuccess = "MedievalEffectSuccessParry";
        [DataField]
        public string ParryEffectWindow = "MedievalEffectWindowParry";

        [DataField]
        public SoundSpecifier ParryWindowSound = new SoundCollectionSpecifier("MeleeParryWindow");

        /// <summary>How many seconds before parry input an impact can still qualify for a normal parry.</summary>
        [DataField, AutoNetworkedField]
        [ViewVariables(VVAccess.ReadWrite)]
        public float NormalParryBeforeWindow = 0.033f;

        /// <summary>Perfect parry duration in seconds.</summary>
        [DataField, AutoNetworkedField]
        [ViewVariables(VVAccess.ReadWrite)]
        public float ParryWindow = 0.066f;

        /// <summary>Normal parry duration in seconds after the perfect window.</summary>
        [DataField, AutoNetworkedField]
        [ViewVariables(VVAccess.ReadWrite)]
        public float NormalParryAfterWindow = 0.066f;

        [DataField, AutoNetworkedField]
        [ViewVariables(VVAccess.ReadWrite)]
        public float ParryCooldown = 4f;

        [DataField]
        public float ParryUseDelay = 1.25f;

        [DataField]
        public float ParryStaminaDamage = 20f;

        [DataField]
        public int ParriedPoiseDamage = 25;

        [DataField]
        public float ParriedAttackLockout = 1.5f;

        [DataField, AutoNetworkedField]
        public TimeSpan LastParryTime;
    }

    [RegisterComponent, NetworkedComponent]
    public sealed partial class MeleeParryStaminaComponent : Component
    {
        [DataField]
        public float ParryChanse = 0.75f;

        [DataField]
        public float ParriedAgo = 0.5f;

        [DataField]
        public float ParriedTime = 0.5f;
    }
}

