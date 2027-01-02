using System;
using System.Collections.Generic;
using System.Text;

namespace Sharp.EL9300 {
	interface ITokenInsertable {

		bool InsertToken(byte token);
		bool CanInsertToken(byte token);

	}
}
