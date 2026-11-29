using System.Linq;
using NUnit.Framework;

namespace OurTaiko.Tests
{
    // The login panel as a drum works it (LoginPanelFlow): one ring of choices for the ka, the don
    // taking the one under the cursor, and what each key asks the panel to do.
    public sealed class LoginPanelLogicTests
    {
        static LoginPanelFlow.Kind[] Kinds(LoginPanelFlow flow) => flow.Items.Select(item => item.Kind).ToArray();

        [Test]
        public void TheRingIsTheSavedAccountsThenAGuestThenTheTwoWaysToSignIn()
        {
            var flow = new LoginPanelFlow(2, null, LoginPanelFlow.PreferNone);
            Assert.That(Kinds(flow), Is.EqualTo(new[]
            {
                LoginPanelFlow.Kind.Account, LoginPanelFlow.Kind.Account, LoginPanelFlow.Kind.Guest, LoginPanelFlow.Kind.Browser, LoginPanelFlow.Kind.Qr,
            }));
            Assert.That(flow.Cursor, Is.EqualTo(0), "the first saved account");
            Assert.That(flow.Move(-1), Is.EqualTo(LoginPanelFlow.Act.Moved));
            Assert.That(flow.Current.Kind, Is.EqualTo(LoginPanelFlow.Kind.Qr), "the left ka goes round");
            Assert.That(flow.Move(1), Is.EqualTo(LoginPanelFlow.Act.Moved));
            Assert.That(flow.Cursor, Is.EqualTo(0));
        }

        [Test]
        public void TheCursorStartsOnWhomTheSeatLastPlayedAs()
        {
            Assert.That(new LoginPanelFlow(3, null, 2).Cursor, Is.EqualTo(2));
            Assert.That(new LoginPanelFlow(3, null, LoginPanelFlow.PreferGuest).Current.Kind, Is.EqualTo(LoginPanelFlow.Kind.Guest));
            Assert.That(new LoginPanelFlow(0, null, LoginPanelFlow.PreferNone).Current.Kind, Is.EqualTo(LoginPanelFlow.Kind.Browser),
                "With nothing saved the panel offers signing in.");
            Assert.That(new LoginPanelFlow(3, null, 7).Cursor, Is.EqualTo(0), "An account that is gone falls to the first.");
        }

        [Test]
        public void AnAccountTheOtherSeatPlaysAsIsPassedOver()
        {
            var flow = new LoginPanelFlow(2, index => index == 0, 0);
            Assert.That(flow.Items[0].Enabled, Is.False);
            Assert.That(flow.Cursor, Is.EqualTo(1), "not on the taken one, though it was the last");
            flow.Move(-1);
            Assert.That(flow.Current.Kind, Is.EqualTo(LoginPanelFlow.Kind.Qr), "the ka steps over it");
            Assert.That(flow.Pick(0), Is.EqualTo(LoginPanelFlow.Act.None), "and a tap does not take it");

            var alone = new LoginPanelFlow(1, index => true, 0);
            Assert.That(alone.Current.Kind, Is.EqualTo(LoginPanelFlow.Kind.Browser));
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
        }

        [Test]
        public void ANewAccountWaitsThenAsksWhetherToKeepItThenSignsIn()
        {
            var flow = new LoginPanelFlow(0, null, LoginPanelFlow.PreferNone);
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
            Assert.That(flow.Pick(4), Is.EqualTo(LoginPanelFlow.Act.Authorize));
            Assert.That(flow.Method, Is.EqualTo(LoginPanelFlow.Kind.Qr));
            Assert.That(flow.Pick(0), Is.EqualTo(LoginPanelFlow.Act.None), "Nothing is picked while waiting.");
            Assert.That(flow.Answer(false), Is.EqualTo(LoginPanelFlow.Act.None));
            flow.Authorized();
            Assert.That(flow.Answer(false), Is.EqualTo(LoginPanelFlow.Act.SignIn));
            Assert.That(flow.Save, Is.False);
        }
    }
}
