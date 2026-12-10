using System.Linq;
using NUnit.Framework;

namespace OurTaiko.Tests
{
    /// <summary>
    /// The login panel as a drum works it (LoginPanelFlow): a ring of choices for the ka on the
    /// left, the two ways to sign in on the right, the don taking the one under the cursor, and
    /// what each key asks the panel to do.
    /// </summary>
    public sealed class LoginPanelLogicTests
    {
        static LoginPanelFlow.Kind[] Kinds(LoginPanelFlow flow) => flow.Items.Select(item => item.Kind).ToArray();

        [Test]
        public void TheRingIsAGuestThenANewAccountThenTheAccountsFromTheOneUsedLast()
        {
            var flow = new LoginPanelFlow(3, null, LoginPanelFlow.PreferNone);
            Assert.That(Kinds(flow), Is.EqualTo(new[]
            {
                LoginPanelFlow.Kind.Guest, LoginPanelFlow.Kind.New, LoginPanelFlow.Kind.Account, LoginPanelFlow.Kind.Account, LoginPanelFlow.Kind.Account,
                LoginPanelFlow.Kind.Browser, LoginPanelFlow.Kind.Qr,
            }));
            Assert.That(flow.RingCount, Is.EqualTo(5));
            Assert.That(flow.Current.Account, Is.EqualTo(0), "It starts on the account used last.");
            Assert.That(flow.Front, Is.EqualTo(flow.Cursor));

            Assert.That(flow.Move(-1), Is.EqualTo(LoginPanelFlow.Act.Moved));
            Assert.That(flow.Current.Kind, Is.EqualTo(LoginPanelFlow.Kind.New), "A new account is one ka to the left");
            flow.Move(-1);
            Assert.That(flow.Current.Kind, Is.EqualTo(LoginPanelFlow.Kind.Guest), "and the guest one more.");
            flow.Move(-1);
            Assert.That(flow.Current.Account, Is.EqualTo(2), "The ring closes on the account used longest ago.");

            flow.Move(1); flow.Move(1); flow.Move(1);
            Assert.That(flow.Current.Account, Is.EqualTo(0));
            flow.Move(1);
            Assert.That(flow.Current.Account, Is.EqualTo(1), "To the right the accounts get older.");
            flow.Move(1); flow.Move(1);
            Assert.That(flow.Current.Kind, Is.EqualTo(LoginPanelFlow.Kind.Guest), "The ka never leaves the ring by itself.");
        }

        [Test]
        public void TheDonOnTheNewAccountGoesToTheWaysToSignInAndAKaPastThemComesBack()
        {
            var flow = new LoginPanelFlow(1, null, LoginPanelFlow.PreferNone);
            flow.Move(-1);
            Assert.That(flow.Confirm(), Is.EqualTo(LoginPanelFlow.Act.Moved));
            Assert.That(flow.Current.Kind, Is.EqualTo(LoginPanelFlow.Kind.Browser));
            Assert.That(flow.OnRing, Is.False);
            Assert.That(flow.Front, Is.EqualTo(LoginPanelFlow.NewIndex), "The new account still faces the player.");
            Assert.That(flow.State, Is.EqualTo(LoginPanelFlow.Phase.Choose));

            flow.Move(1);
            Assert.That(flow.Current.Kind, Is.EqualTo(LoginPanelFlow.Kind.Qr));
            flow.Move(-1);
            Assert.That(flow.Current.Kind, Is.EqualTo(LoginPanelFlow.Kind.Browser));
            Assert.That(flow.Move(-1), Is.EqualTo(LoginPanelFlow.Act.Moved));
            Assert.That(flow.Current.Kind, Is.EqualTo(LoginPanelFlow.Kind.New), "Past the first way is back on the ring");

            flow.Confirm(); flow.Move(1);
            Assert.That(flow.Move(1), Is.EqualTo(LoginPanelFlow.Act.Moved));
            Assert.That(flow.Current.Kind, Is.EqualTo(LoginPanelFlow.Kind.New), "and so is past the last.");
            flow.Move(1);
            Assert.That(flow.Current.Kind, Is.EqualTo(LoginPanelFlow.Kind.Account), "From there the ring turns as before.");
        }

        [Test]
        public void TheCursorStartsOnWhoeverSitsThereElseOnTheAccountUsedLast()
        {
            Assert.That(new LoginPanelFlow(3, null, 2).Current.Account, Is.EqualTo(2), "the seat's own player, back from a credit");
            Assert.That(new LoginPanelFlow(3, null, LoginPanelFlow.PreferGuest).Current.Account, Is.EqualTo(0),
                "The account used last, whatever the seat last played as.");
            Assert.That(new LoginPanelFlow(0, null, LoginPanelFlow.PreferGuest).Current.Kind, Is.EqualTo(LoginPanelFlow.Kind.Guest));
            Assert.That(new LoginPanelFlow(0, null, LoginPanelFlow.PreferNone).Current.Kind, Is.EqualTo(LoginPanelFlow.Kind.New),
                "With no account here the panel offers signing in.");
            Assert.That(new LoginPanelFlow(3, null, 7).Current.Account, Is.EqualTo(0), "An account that is gone falls to the first.");
        }

        [Test]
        public void AnAccountTheOtherSeatPlaysAsIsPassedOver()
        {
            var flow = new LoginPanelFlow(2, index => index == 0, 0);
            Assert.That(flow.Items[LoginPanelFlow.FirstAccount].Enabled, Is.False);
            Assert.That(flow.Current.Account, Is.EqualTo(1), "not on the taken one, though it was used last");
            flow.Move(-1);
            Assert.That(flow.Current.Kind, Is.EqualTo(LoginPanelFlow.Kind.New), "the ka steps over it");
            Assert.That(flow.Pick(LoginPanelFlow.FirstAccount), Is.EqualTo(LoginPanelFlow.Act.None), "and a tap does not take it");

            var alone = new LoginPanelFlow(1, index => true, 0);
            Assert.That(alone.Current.Kind, Is.EqualTo(LoginPanelFlow.Kind.New));
        }

        [Test]
        public void TheDonTakesTheChoiceUnderTheCursor()
        {
            var saved = new LoginPanelFlow(1, null, 0);
            Assert.That(saved.Confirm(), Is.EqualTo(LoginPanelFlow.Act.UseAccount));
            Assert.That(saved.State, Is.EqualTo(LoginPanelFlow.Phase.Working));
            Assert.That(saved.Confirm(), Is.EqualTo(LoginPanelFlow.Act.None), "A sign-in under way takes no keys.");
            Assert.That(saved.Back(), Is.EqualTo(LoginPanelFlow.Act.None));
            saved.Failed();
            Assert.That(saved.State, Is.EqualTo(LoginPanelFlow.Phase.Choose));

            var guest = new LoginPanelFlow(0, null, LoginPanelFlow.PreferGuest);
            Assert.That(guest.Confirm(), Is.EqualTo(LoginPanelFlow.Act.UseGuest));

            var back = new LoginPanelFlow(0, null, LoginPanelFlow.PreferNone);
            Assert.That(back.Back(), Is.EqualTo(LoginPanelFlow.Act.Close));
            back.Confirm();
            Assert.That(back.Back(), Is.EqualTo(LoginPanelFlow.Act.Close), "From the ways to sign in too.");
        }

        [Test]
        public void ANewAccountWaitsThenAsksWhetherToKeepItThenSignsIn()
        {
            var flow = new LoginPanelFlow(0, null, LoginPanelFlow.PreferNone);
            flow.Confirm();
            Assert.That(flow.Confirm(), Is.EqualTo(LoginPanelFlow.Act.Authorize));
            Assert.That(flow.State, Is.EqualTo(LoginPanelFlow.Phase.Waiting));
            Assert.That(flow.Method, Is.EqualTo(LoginPanelFlow.Kind.Browser));
            Assert.That(flow.Confirm(), Is.EqualTo(LoginPanelFlow.Act.Reopen), "The don opens the browser again.");

            flow.Authorized();
            Assert.That(flow.State, Is.EqualTo(LoginPanelFlow.Phase.AskSave));
            Assert.That(flow.Save, Is.True, "Keeping it is the first answer.");
            Assert.That(flow.Back(), Is.EqualTo(LoginPanelFlow.Act.None), "The question is answered, not left.");
            Assert.That(flow.Move(1), Is.EqualTo(LoginPanelFlow.Act.Moved));
            Assert.That(flow.Save, Is.False);
            Assert.That(flow.Confirm(), Is.EqualTo(LoginPanelFlow.Act.SignIn));
            Assert.That(flow.State, Is.EqualTo(LoginPanelFlow.Phase.Working));
        }

        [Test]
        public void AKaGivesUpTheWaitForAnAuthorization()
        {
            var flow = new LoginPanelFlow(0, null, LoginPanelFlow.PreferNone);
            flow.Confirm();
            flow.Move(1);
            Assert.That(flow.Confirm(), Is.EqualTo(LoginPanelFlow.Act.Authorize));
            Assert.That(flow.Method, Is.EqualTo(LoginPanelFlow.Kind.Qr));
            Assert.That(flow.Confirm(), Is.EqualTo(LoginPanelFlow.Act.None), "A QR code has nothing to open again.");
            Assert.That(flow.Move(-1), Is.EqualTo(LoginPanelFlow.Act.Cancel));
            Assert.That(flow.State, Is.EqualTo(LoginPanelFlow.Phase.Choose));
            Assert.That(flow.Current.Kind, Is.EqualTo(LoginPanelFlow.Kind.Qr), "back where the cursor was");

            flow.Confirm();
            flow.Failed();
            Assert.That(flow.State, Is.EqualTo(LoginPanelFlow.Phase.Choose), "An authorization that fails returns to the choices.");
        }

        [Test]
        public void ATapTakesAChoiceOrAnAnswerDirectly()
        {
            var flow = new LoginPanelFlow(2, null, 0);
            Assert.That(flow.Pick(LoginPanelFlow.FirstAccount + 1), Is.EqualTo(LoginPanelFlow.Act.Moved), "A choice of the ring first turns to the player");
            Assert.That(flow.Current.Account, Is.EqualTo(1));
            Assert.That(flow.State, Is.EqualTo(LoginPanelFlow.Phase.Choose));
            Assert.That(new LoginPanelFlow(2, null, 0).Pick(LoginPanelFlow.FirstAccount), Is.EqualTo(LoginPanelFlow.Act.UseAccount), "and the one facing them is taken.");
            Assert.That(flow.Pick(flow.QrIndex), Is.EqualTo(LoginPanelFlow.Act.Authorize));
            Assert.That(flow.Method, Is.EqualTo(LoginPanelFlow.Kind.Qr));
            Assert.That(flow.Pick(LoginPanelFlow.GuestIndex), Is.EqualTo(LoginPanelFlow.Act.None), "Nothing is picked while waiting.");
            Assert.That(flow.Answer(false), Is.EqualTo(LoginPanelFlow.Act.None));
            flow.Authorized();
            Assert.That(flow.Answer(false), Is.EqualTo(LoginPanelFlow.Act.SignIn));
            Assert.That(flow.Save, Is.False);
        }
    }
}
