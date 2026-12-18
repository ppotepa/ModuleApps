"""Dependency lanes for offline graph inspection. No browser scripts or network dependencies."""
from html import escape


def render(edges, features):
    title = "Feature dependencies" if features else "Module dependencies"
    count = len(edges)
    column = max([320] + [10*len(label)+52 for edge in edges for label in edge[:3]])
    width, height = column*3+80, 120+count*104
    result = [
        f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 {width} {height}" role="img">',
        f'<title>{title}</title>',
        '<style>text{font-family:Segoe UI,Arial,sans-serif;fill:#ebf3fa;font-size:17px}'
        '.meta{font-size:12px;letter-spacing:1.5px;fill:#9db7cf}</style>',
        '<rect width="100%" height="100%" fill="#0b1624" rx="14"/>',
        f'<text x="32" y="34" class="meta">MODULEAPPS  /  DECLARED ROUTES  /  {count}</text>',
        f'<text x="32" y="72" style="font-size:26px;font-weight:600">{title}</text>',
    ]
    for index,(source,target,op,relation) in enumerate(sorted(edges)):
        y = 98 + index*104
        color = '#65dfc3' if relation == 'request' else '#f7be76'
        for x,label in [(32,source),(width-column-32,target)]:
            module,_,feature = label.partition('/')
            result.extend([
                f'<rect x="{x}" y="{y}" width="{column}" height="80" rx="9" fill="#16293e" stroke="#33516b"/>',
                f'<text x="{x+20}" y="{y+28}" class="meta">{escape(module if feature else "MODULE")}</text>',
                f'<text x="{x+20}" y="{y+57}">{escape(feature or module)}</text>',
            ])
        x1,x2 = 32+column,width-column-32
        result.extend([
            f'<path d="M{x1} {y+43}H{x2-4}" stroke="{color}" stroke-width="2"/>',
            f'<path d="M{x2} {y+43}l-12 -6v12z" fill="{color}"/>',
            f'<text x="{width//2}" y="{y+29}" text-anchor="middle" style="fill:{color}">{escape(op)}</text>',
            f'<text x="{width//2}" y="{y+67}" text-anchor="middle" class="meta">{escape(relation.upper())}</text>',
        ])
    return '\n'.join([*result,'</svg>'])
