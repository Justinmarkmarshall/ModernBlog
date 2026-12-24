import { useEffect, useState } from 'react';
import { session } from './session';

export function SessionButton() {
  const [signedIn, setSignedIn] = useState<boolean>();
  const [failed, setFailed] = useState(false);
  useEffect(() => {
    void session?.getUser().then(user => setSignedIn(!!user && !user.expired));
  }, []);
  if (!session || signedIn === undefined) return null;

  async function changeSession() {
    try {
      if (signedIn) await session!.signoutRedirect();
      else await session!.signinRedirect();
    } catch {
      if (signedIn) location.replace('/');
      else setFailed(true);
    }
  }

  return (
    <>
      {failed && <span role="alert">Sign-in unavailable.</span>}
      <button className="button" onClick={changeSession}>{signedIn ? 'Sign out' : 'Sign in'}</button>
    </>
  );
}
