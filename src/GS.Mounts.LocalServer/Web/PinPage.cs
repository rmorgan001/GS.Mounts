/* Copyright(C) 2019-2026 Rob Morgan (robert.morgan.e@gmail.com)

    This program is free software: you can redistribute it and/or modify
    it under the terms of the GNU General Public License as published
    by the Free Software Foundation, either version 3 of the License, or
    (at your option) any later version.

    This program is distributed in the hope that it will be useful,
    but WITHOUT ANY WARRANTY; without even the implied warranty of
    MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
    GNU General Public License for more details.

    You should have received a copy of the GNU General Public License
    along with this program.  If not, see <https://www.gnu.org/licenses/>.
 */
namespace GS.Mounts.LocalServer.Web;

/// <summary>
/// The PIN keypad, a page of its own so that it needs nothing the PIN guards. Dark, with a red mode that is the one the
/// hand control remembers on the device. Three digits are sent as they are entered.
/// </summary>
public static class PinPage
{
    /// <summary>The page.</summary>
    public const string Html = """
        <!DOCTYPE html>
        <html lang="en"><head><meta charset="utf-8">
        <meta name="viewport" content="width=device-width, initial-scale=1, maximum-scale=1, user-scalable=no">
        <title>GS.Mounts</title>
        <style>
        html,body{margin:0;height:100%;background:#050505;color:#9a9a9a;font:20px system-ui,sans-serif;
          touch-action:manipulation;-webkit-user-select:none;user-select:none;-webkit-touch-callout:none}
        body.red{color:#a01010}
        main{height:100%;display:flex;flex-direction:column;align-items:center;justify-content:center;gap:16px}
        #dots{font-size:40px;letter-spacing:16px;height:48px}
        #note{height:24px;font-size:16px}
        .pad{display:grid;grid-template-columns:repeat(3,84px);gap:12px}
        button{height:84px;font-size:32px;background:#161616;color:inherit;border:1px solid #303030;border-radius:14px}
        button:active{background:#2a2a2a}
        body.red button{background:#120000;border-color:#400000}
        </style></head>
        <body><main>
        <div>PIN</div><div id="dots">&nbsp;</div><div id="note">&nbsp;</div>
        <div class="pad">
        <button>1</button><button>2</button><button>3</button>
        <button>4</button><button>5</button><button>6</button>
        <button>7</button><button>8</button><button>9</button>
        <button id="clear">&#x2715;</button><button>0</button><button id="back">&#x232B;</button>
        </div></main>
        <script>
        try{if(localStorage.getItem('gs-hc-red')==='1')document.body.classList.add('red')}catch(e){}
        var pin='',dots=document.getElementById('dots'),note=document.getElementById('note');
        function show(){dots.textContent=pin.length?'\u25CF'.repeat(pin.length):'\u00a0'}
        async function send(){
          var r=await fetch('/hc/pin',{method:'POST',headers:{'Content-Type':'application/x-www-form-urlencoded'},body:'pin='+pin});
          if(r.status===204){location.reload();return}
          pin='';show();
          note.textContent=r.status===429?'Too many tries. Try again later.':r.status===403?'Not taken under this name: use the address of the server.':'Wrong PIN';
        }
        document.querySelectorAll('.pad button').forEach(function(b){b.addEventListener('click',function(){
          if(b.id==='clear'){pin='';note.textContent='\u00a0'}
          else if(b.id==='back'){pin=pin.slice(0,-1)}
          else if(pin.length<3){pin+=b.textContent;note.textContent='\u00a0'}
          show();if(pin.length===3)send();
        })});
        </script></body></html>
        """;
}
