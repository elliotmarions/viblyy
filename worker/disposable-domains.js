/*
 * Viblyy — the mail domains an account cannot be made with.
 *
 * Addresses that are handed out to anyone and thrown away after ten minutes: an account on
 * one belongs to nobody, and it is how one person would make a new account each day once the
 * free tier counts ducks (docs/accounts.md, phase 2). The Worker's
 * POST /api/account/registration refuses them when WorkOS asks.
 *
 * One domain per line, lower case, sorted. A domain here also covers what is under it:
 * `mailinator.com` refuses `anything.mailinator.com` too.
 *
 * The list began as the services that are certain, written by hand. These services add
 * domains every week, so the rest comes from the list the community keeps
 * (github.com/disposable-email-domains/disposable-email-domains, CC0), added to this file by:
 *   node tools/update-disposable-domains.mjs
 * which refuses to write a list that names an ordinary mail provider. Alias services a
 * person keeps (SimpleLogin, addy.io, Firefox Relay, iCloud's Hide My Email, DuckDuckGo) are
 * deliberately not here: the address is permanent and its owner reads it.
 */

export const DISPOSABLE = new Set(`
10mail.org
10minemail.com
10minutemail.com
10minutemail.net
1secmail.com
1secmail.net
1secmail.org
20minutemail.com
armyspy.com
binkmail.com
bobmail.info
burnermail.io
chammy.info
chitthi.in
cuvox.de
dayrep.com
devnullmail.com
discard.email
discardmail.com
dispostable.com
dropmail.me
einrot.com
emailfake.com
emailondeck.com
emltmp.com
fakeinbox.com
fakemailgenerator.com
fexbox.org
fexpost.com
fleckens.hu
getairmail.com
getnada.com
grr.la
guerrillamail.biz
guerrillamail.com
guerrillamail.de
guerrillamail.info
guerrillamail.net
guerrillamail.org
guerrillamailblock.com
gustr.com
harakirimail.com
inboxkitten.com
inpwa.com
intopwa.com
jetable.org
jourrapide.com
letthemeatspam.com
mail-temp.com
mailbox.in.ua
mailcatch.com
maildrop.cc
mailexpire.com
mailforspam.com
mailinater.com
mailinator.com
mailinator.net
mailinator2.com
mailmetrash.com
mailnesia.com
mailnull.com
mailsac.com
mailto.plus
mintemail.com
minuteinbox.com
moakt.com
mohmal.com
mytemp.email
nada.email
notmailinator.com
pokemail.net
reallymymail.com
rhyta.com
rover.info
safetymail.info
sendspamhere.com
sharklasers.com
sogetthis.com
spam4.me
spambox.us
spamgourmet.com
spamherelots.com
spamthisplease.com
streetwisemail.com
superrito.com
suremail.info
teleworm.us
temp-mail.io
temp-mail.org
temp-mail.ru
tempail.com
tempinbox.com
tempmailaddress.com
tempmailo.com
tempr.email
thisisnotmyrealemail.com
throwawaymail.com
tmpmail.net
tmpmail.org
tofeat.com
tradermail.info
trash-mail.com
trashmail.com
trashmail.de
trashmail.net
trbvm.com
veryrealemail.com
wegwerfmail.de
wegwerfmail.net
wegwerfmail.org
yomail.info
yopmail.com
yopmail.fr
yopmail.net
zippymail.info
`.trim().split(/\s+/));

/**
 * Whether the address is at a throwaway mail service: its domain, or any domain that one is
 * under, is on the list. An address with no domain is not this file's to judge — WorkOS
 * refuses it itself.
 */
export function isDisposable(email) {
  const labels = email.slice(email.lastIndexOf("@") + 1).trim().toLowerCase().replace(/\.$/, "").split(".");
  for (let i = 0; i < labels.length - 1; i++) {
    if (DISPOSABLE.has(labels.slice(i).join("."))) return true;
  }
  return false;
}
