using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace CE_MagazineFed
{
    /// <summary>
    /// Unloads a Thing_CEMagazine on the map into loose AmmoThing stacks.
    /// </summary>
    public class JobDriver_UnloadMagazine : JobDriver
    {
        private Thing_CEMagazine Magazine => TargetThingA as Thing_CEMagazine;

        public override string GetReport()
        {
            if (Magazine != null)
            {
                return "CEMF_Mote_UnloadingMag".Translate(Magazine.LabelShort);
            }
            return base.GetReport();
        }

        public override bool TryMakePreToilReservations(bool errorOnFailed)
        {
            return pawn.Reserve(TargetA, job, 1, -1, null, errorOnFailed);
        }

        protected override IEnumerable<Toil> MakeNewToils()
        {
            this.FailOnDespawnedNullOrForbidden(TargetIndex.A);
            this.FailOn(() => Magazine == null || Magazine.IsEmpty || Magazine.IsBurning() || (!job.playerForced && !Magazine.designatedForUnload));

            yield return Toils_Goto.GotoThing(TargetIndex.A, PathEndMode.ClosestTouch);

            Toil wait = new Toil { actor = pawn };
            wait.initAction = () =>
            {
                int count = Magazine?.LoadedCount ?? 1;
                wait.defaultDuration = Mathf.Clamp(count * 3, 20, 180);
                ticksLeftThisToil = wait.defaultDuration;
            };
            wait.defaultCompleteMode = ToilCompleteMode.Delay;
            wait.FailOnCannotTouch(TargetIndex.A, PathEndMode.ClosestTouch);
            yield return wait.WithProgressBarToilDelay(TargetIndex.A);

            Toil finish = new Toil();
            finish.initAction = () =>
            {
                var mag = Magazine;
                if (mag == null || mag.Destroyed) return;
                mag.UnloadAllRounds(null);
                mag.designatedForUnload = false;
                if ((CE_MagazineFedMod.Settings?.destroyShellOnUnload ?? true) && mag.IsEmpty && !mag.Destroyed)
                {
                    mag.Destroy(DestroyMode.Vanish);
                }
            };
            finish.defaultCompleteMode = ToilCompleteMode.Instant;
            yield return finish;
        }
    }
}
